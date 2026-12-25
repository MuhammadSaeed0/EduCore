import {
  OfflinePublicKey,
  addMonths,
  checkCode,
  customerMessage,
  formatDeviceId,
  importKeyFile,
  isDeviceId,
  issueCode,
  normalizeDeviceId,
  openKey,
  sealKey,
} from './offline-licence';
import { TestKey, makeTestKey } from '../testing/offline-key';

/** Few rounds: how many there are is the page's choice, and it asks for the full number. */
const rounds = 1000;
const passphrase = 'جملة سر طويلة 2026';
const device = 'K7Q2M9XH4TR8WC3X';
const customer = { name: 'سنتر النور', issued: '2026-12-26', expires: '2027-01-26', device };

const seller: OfflinePublicKey = {
  x: 'U8B7QieViilw93w9DnIsou1bN3odgl5fS6feMLmRoK8',
  y: 'wfxh5aKy3iFqFyX8cZoVmGHY5--F0co2GYFHmIWpkFA',
};

const payloadOf = (code: string) => {
  const base64 = code.split('.')[1].replace(/-/g, '+').replace(/_/g, '/');
  const bytes = Uint8Array.from(atob(base64), (c) => c.charCodeAt(0));
  return new TextDecoder().decode(bytes);
};

describe('activation codes of the offline copy', () => {
  let key: TestKey;
  let signing: CryptoKey;

  beforeAll(async () => {
    key = await makeTestKey();
    signing = (await importKeyFile(key.pem, key.publicKey))!.key;
  });

  it('makes a code that says what was asked, in the form the copies read', async () => {
    const code = await issueCode(signing, customer);
    expect(code).toMatch(/^EC1\.[\w-]+\.[\w-]{86}$/);
    const id = (JSON.parse(payloadOf(code)) as { id: string }).id;
    expect(id).toMatch(/^[\da-f]{8}(-[\da-f]{4}){3}-[\da-f]{12}$/);
    expect(payloadOf(code)).toBe(
      `{"v":2,"id":"${id}","name":"سنتر النور","issued":"2026-12-26","expires":"2027-01-26","device":"${device}"}`,
    );
    expect(await checkCode(code, key.publicKey)).toEqual({ version: 2, id, ...customer });
  });

  it('leaves out the device and the last day when there is none, and never repeats an id', async () => {
    const open = { ...customer, device: null, expires: null };
    const codes = [await issueCode(signing, open), await issueCode(signing, open)];
    const payloads = codes.map((c) => JSON.parse(payloadOf(c)) as Record<string, unknown>);
    expect(Object.keys(payloads[0])).toEqual(['v', 'id', 'name', 'issued']);
    expect(payloads[0]['id']).not.toBe(payloads[1]['id']);
    expect(await checkCode(codes[0], key.publicKey)).toMatchObject({ device: null, expires: null });
  });

  it('refuses a changed code, another key and anything that is not a code', async () => {
    const code = await issueCode(signing, customer);
    const [prefix, payload, signature] = code.split('.');
    const forged = btoa(
      payloadOf(code)
        .replace(/[^ -~]+/g, 'x')
        .replace('2027', '2099'),
    )
      .replace(/\+/g, '-')
      .replace(/\//g, '_')
      .replace(/=+$/, '');
    for (const bad of [
      `${prefix}.${forged}.${signature}`,
      `EC2.${payload}.${signature}`,
      `${prefix}.${payload}`,
      `${prefix}.%%.${signature}`,
      'hello',
      '',
    ]) {
      expect(await checkCode(bad, key.publicKey)).toBeNull();
    }
    expect(await checkCode(code, seller)).toBeNull();
  });

  it("reads a code made with the seller's own tools", async () => {
    const code =
      'EC1.eyJ2IjoyLCJpZCI6ImNhZDg3YmU1LTQwMmUtNDZlMy1iOTI1LTU0MzU2OGUzMTY5NyIsIm5hbWUiOiLYs9mG2KrYsSDYp9mE2KfYrtiq2KjYp9ixIiwiaXNzdWVkIjoiMjAyNi0xMi0yNSIsImV4cGlyZXMiOiIyMDI3LTA2LTMwIiwiZGV2aWNlIjoiSzdRMk05WEg0VFI4V0MzWCJ9.pnIga2mZVZoKdfRlkwWj-u1G963o7-c5w0BXB2BvJMN_wY34nPI_ogu5ieKNa0qld4QDBf3WC-hF-_4l4Bqcow';
    expect(await checkCode(code, seller)).toEqual({
      version: 2,
      id: 'cad87be5-402e-46e3-b925-543568e31697',
      name: 'سنتر الاختبار',
      issued: '2026-12-25',
      expires: '2027-06-30',
      device,
    });
  });

  it('reads a code broken over lines by a message', async () => {
    const code = await issueCode(signing, customer);
    const broken = ` ${code.slice(0, 40)}\n${code.slice(40, 90)}\r\n ${code.slice(90)} `;
    expect(await checkCode(broken, key.publicKey)).toMatchObject({ name: 'سنتر النور' });
  });
});

describe('the seller key', () => {
  let key: TestKey;

  beforeAll(async () => (key = await makeTestKey()));

  it('is taken from its file only when it is the one the copies trust', async () => {
    const taken = await importKeyFile(key.pem, key.publicKey);
    // A page script cannot read it back out of the browser.
    expect(taken!.key.extractable).toBe(false);
    expect(await importKeyFile(key.pem, seller)).toBeNull();
    expect(await importKeyFile('-----BEGIN PUBLIC KEY-----\nAAAA\n', key.publicKey)).toBeNull();
    expect(await importKeyFile('not a key', key.publicKey)).toBeNull();
  });

  it('is sealed so that only the passphrase opens it, and the proof covers what is sent', async () => {
    const taken = (await importKeyFile(key.pem, key.publicKey))!;
    const sealed = await sealKey(taken, passphrase, rounds);
    expect(sealed.iterations).toBe(rounds);
    expect([sealed.salt, sealed.iv].map((v) => atob(v).length)).toEqual([16, 12]);
    const body = key.pem.replace(/-----[^-]+-----|\s/g, '');
    expect(JSON.stringify(sealed)).not.toContain(body.slice(10, 40));

    const url = (v: string) => v.replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
    const text = `EK1.${rounds}.${url(sealed.salt)}.${url(sealed.iv)}.${url(sealed.cipher)}`;
    expect(await key.verify(text, sealed.proof)).toBe(true);

    const opened = await openKey(sealed, passphrase, key.publicKey);
    expect(opened!.extractable).toBe(false);
    expect(await checkCode(await issueCode(opened!, customer), key.publicKey)).not.toBeNull();

    expect(await openKey(sealed, `${passphrase} `, key.publicKey)).toBeNull();
    expect(await openKey(sealed, 'جملة سر أخرى 2026', key.publicKey)).toBeNull();
    expect(await openKey(sealed, passphrase, seller)).toBeNull();
  });

  it('is sealed differently each time, even with the same passphrase', async () => {
    const taken = (await importKeyFile(key.pem, key.publicKey))!;
    const [a, b] = [
      await sealKey(taken, passphrase, rounds),
      await sealKey(taken, passphrase, rounds),
    ];
    expect(a.salt).not.toBe(b.salt);
    expect(a.iv).not.toBe(b.iv);
    expect(a.cipher).not.toBe(b.cipher);
  });

  it('opens with the same passphrase typed on another keyboard', async () => {
    // "é" as one letter and as "e" with an accent look the same and are typed differently.
    const taken = (await importKeyFile(key.pem, key.publicKey))!;
    const sealed = await sealKey(taken, 'caf\u00e9 caf\u00e9 caf\u00e9', rounds);
    expect(await openKey(sealed, 'cafe\u0301 cafe\u0301 cafe\u0301', key.publicKey)).not.toBeNull();
  });
});

describe('device numbers', () => {
  it('reads one as customers send it, and knows a typo', () => {
    expect(normalizeDeviceId(' k7q2-m9xh 4tr8-wc3x ')).toBe(device);
    expect(normalizeDeviceId('oil')).toBe('011');
    expect(isDeviceId('k7q2-m9xh-4tr8-wc3x')).toBe(true);
    expect(isDeviceId('K7Q2-M9XH-4TR8-WC3Y')).toBe(false);
    expect(isDeviceId('7KQ2-M9XH-4TR8-WC3X')).toBe(false);
    expect(isDeviceId('K7Q2-M9XH-4TR8')).toBe(false);
    expect(isDeviceId('')).toBe(false);
    expect(formatDeviceId(device)).toBe('K7Q2-M9XH-4TR8-WC3X');
  });
});

describe('addMonths', () => {
  it('keeps the day unless the month is shorter', () => {
    expect(addMonths('2026-12-26', 1)).toBe('2027-01-26');
    expect(addMonths('2027-01-31', 1)).toBe('2027-02-28');
    expect(addMonths('2027-08-31', 6)).toBe('2028-02-29');
    expect(addMonths('2026-12-26', 12)).toBe('2027-12-26');
  });
});

describe('the message sent with a code', () => {
  it('says where to paste it, on which device and until when', () => {
    expect(customerMessage({ ...customer }, 'EC1.a.b').split('\n')).toEqual([
      'مرحبًا،',
      'هذا كود تفعيل البرنامج الخاص بـ سنتر النور:',
      '',
      'EC1.a.b',
      '',
      'طريقة التفعيل: افتح البرنامج، والصق الكود في خانة «كود التفعيل»، ثم اضغط «تفعيل».',
      'يعمل هذا الكود على جهاز واحد فقط، رقمه K7Q2-M9XH-4TR8-WC3X.',
      'وهو صالح حتى يوم 26/01/2027.',
    ]);
    const open = customerMessage({ ...customer, device: null, expires: null }, 'EC1.a.b');
    expect(open).toContain('يعمل هذا الكود على أي جهاز.');
    expect(open).toContain('وهو صالح بلا مدة انتهاء.');
  });
});
