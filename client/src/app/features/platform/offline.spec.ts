import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  TestRequest,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import {
  OfflineCode,
  OfflineCodeList,
  OfflineKey,
  OfflineOverview,
  OfflinePackage,
} from '../../core/api/offline-copy.api';
import {
  SealedKeyInput,
  checkCode,
  importKeyFile,
  issueCode,
  sealKey,
} from '../../core/offline-licence';
import { Clock } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { TestKey, makeTestKey } from '../../testing/offline-key';
import { type } from '../../testing/test-helpers';
import { OfflinePage } from './offline.page';

const base = '/api/platform/offline';
const passphrase = 'جملة سر طويلة 2026';
const device = 'K7Q2M9XH4TR8WC3X';

function code(id: number, over: Partial<OfflineCode> = {}): OfflineCode {
  return {
    id,
    name: `عميل ${id}`,
    device,
    issuedOn: '2026-12-01',
    expiresOn: '2027-06-30',
    note: null,
    code: `EC1.code${id}.x`,
    createdAtUtc: '2026-12-01T10:00:00Z',
    createdBy: 'مالك المنصة',
    ...over,
  };
}

const zip: OfflinePackage = {
  fileName: 'EduCore-Offline-2026-12-26.zip',
  size: 1_363_149,
  sha256: 'ab',
  uploadedAtUtc: '2026-12-26T08:00:00Z',
  uploadedBy: 'مالك المنصة',
};

describe('the offline copy page', () => {
  let http: HttpTestingController;
  let key: TestKey;
  let sealed: OfflineKey;
  let copied: string[];

  beforeAll(async () => {
    key = await makeTestKey();
    const { proof, ...kept } = await sealKey(
      (await importKeyFile(key.pem, key.publicKey))!,
      passphrase,
      1000,
    );
    expect(proof).toBeTruthy();
    sealed = { ...kept, updatedAtUtc: '2026-12-26T08:00:00Z', updatedBy: 'مالك المنصة' };
  });

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-26' } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    copied = [];
    // jsdom has no clipboard.
    Object.defineProperty(navigator, 'clipboard', {
      value: { writeText: (text: string) => Promise.resolve(void copied.push(text)) },
      configurable: true,
    });
  });

  afterEach(() => {
    http.verify();
    Reflect.deleteProperty(navigator, 'clipboard');
    vi.restoreAllMocks();
  });

  const overview = (over: Partial<OfflineOverview> = {}): OfflineOverview => ({
    publicKey: key.publicKey,
    key: sealed,
    package: null,
    ...over,
  });

  async function open(
    over: Partial<OfflineOverview> = {},
    list: OfflineCodeList = { codes: [], total: 0 },
  ) {
    const fixture = TestBed.createComponent(OfflinePage);
    fixture.detectChanges();
    http.expectOne(base).flush(overview(over));
    http.expectOne(`${base}/codes`).flush(list);
    await fixture.whenStable();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  const text = (el: Element | null) => el!.textContent!.replace(/\s+/g, ' ').trim();
  const button = (el: Element, label: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => text(b) === label)!;
  const field = (el: Element, id: string) => el.querySelector<HTMLInputElement>(`#${id}`)!;
  const errors = (el: Element) => Array.from(el.querySelectorAll('.field-error')).map(text);

  /** Waits for work the page does outside HTTP: key derivation, signing, reading a file. */
  async function until<T>(fixture: ComponentFixture<unknown>, get: () => T | null): Promise<T> {
    return vi.waitFor(
      () => {
        fixture.detectChanges();
        const value = get();
        if (!value) {
          throw new Error('not yet');
        }
        return value;
      },
      { timeout: 10_000, interval: 10 },
    );
  }

  const request = (method: string, url: string): TestRequest | null =>
    http.match((r) => r.method === method && r.url === url)[0] ?? null;

  function pick(el: Element, id: string, file: File) {
    const input = field(el, id);
    Object.defineProperty(input, 'files', { value: [file], configurable: true });
    input.dispatchEvent(new Event('change'));
  }

  async function unlocked(over: Partial<OfflineOverview> = {}, list?: OfflineCodeList) {
    const page = await open(over, list);
    type(field(page.el, 'key-passphrase'), passphrase);
    button(page.el, 'فتح المفتاح').click();
    await until(page.fixture, () => page.el.querySelector('.new-code'));
    return page;
  }

  // ---- The key ---------------------------------------------------------------------------------

  it('puts the key on the site sealed, and opens it for this page', async () => {
    const { fixture, el } = await open({ key: null });
    expect(el.querySelector('.new-code')).toBeNull();
    pick(el, 'key-file', new File([key.pem], 'private-key.pem'));
    type(field(el, 'new-passphrase'), passphrase);
    type(field(el, 'repeat-passphrase'), passphrase);
    button(el, 'حفظ المفتاح').click();

    const put = await until(fixture, () => request('PUT', `${base}/key`));
    const sent = put.request.body as SealedKeyInput;
    expect(Object.keys(sent).sort()).toEqual(['cipher', 'iterations', 'iv', 'proof', 'salt']);
    // The full number of rounds, and neither the passphrase nor the key itself.
    expect(sent.iterations).toBe(600_000);
    const wire = JSON.stringify(sent);
    expect(wire).not.toContain(passphrase);
    expect(wire).not.toContain(key.pem.split('\n')[1].slice(0, 30));

    put.flush(overview());
    await until(fixture, () => el.querySelector('.new-code'));
    expect(text(el.querySelector('.key-open'))).toContain('المفتاح مفتوح في هذه الصفحة');

    button(el, 'قفل المفتاح').click();
    await fixture.whenStable();
    expect(el.querySelector('.new-code')).toBeNull();
    expect(field(el, 'key-passphrase').value).toBe('');
  });

  it('refuses another key, a short passphrase and two that differ, before sending anything', async () => {
    const { fixture, el } = await open({ key: null });
    button(el, 'حفظ المفتاح').click();
    await fixture.whenStable();
    expect(errors(el)).toEqual(['هذا الحقل مطلوب.', 'هذا الحقل مطلوب.']);

    const other = await makeTestKey();
    pick(el, 'key-file', new File([other.pem], 'private-key.pem'));
    type(field(el, 'new-passphrase'), 'قصيرة');
    button(el, 'حفظ المفتاح').click();
    await fixture.whenStable();
    expect(errors(el)).toEqual(['كلمة السر قصيرة: 12 حرفًا على الأقل.']);

    type(field(el, 'new-passphrase'), passphrase);
    type(field(el, 'repeat-passphrase'), `${passphrase}!`);
    button(el, 'حفظ المفتاح').click();
    await fixture.whenStable();
    expect(errors(el)).toEqual(['الكلمتان غير متطابقتين.']);

    type(field(el, 'repeat-passphrase'), passphrase);
    button(el, 'حفظ المفتاح').click();
    await until(fixture, () => errors(el)[0]?.includes('ليس مفتاح البيع'));
  });

  it('opens only with the right passphrase', async () => {
    const { fixture, el } = await open();
    type(field(el, 'key-passphrase'), 'غير صحيحة أبدًا');
    button(el, 'فتح المفتاح').click();
    await until(fixture, () => errors(el)[0] === 'كلمة سر المفتاح غير صحيحة.');
    expect(el.querySelector('.new-code')).toBeNull();
  });

  it('takes the key off the site only when asked twice', async () => {
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(false);
    const { fixture, el } = await open();
    button(el, 'حذف المفتاح من الموقع').click();
    await fixture.whenStable();
    expect(ask).toHaveBeenCalledOnce();

    ask.mockResolvedValue(true);
    button(el, 'حذف المفتاح من الموقع').click();
    const removal = await until(fixture, () => request('DELETE', `${base}/key`));
    removal.flush(overview({ key: null }));
    await until(fixture, () => el.querySelector('.set-key'));
  });

  // ---- New codes -------------------------------------------------------------------------------

  it('makes a code for one device, and shows it once the server kept it', async () => {
    const { fixture, el } = await unlocked();
    type(field(el, 'code-name'), ' سنتر النور ');
    type(field(el, 'code-device'), 'k7q2-m9xh-4tr8-wc3x');
    type(field(el, 'code-note'), 'دفع 1500');
    await fixture.whenStable();
    expect(text(el.querySelector('.device-good'))).toBe('الرقم سليم: K7Q2-M9XH-4TR8-WC3X');
    // A month from today unless another period is chosen.
    expect(text(el.querySelector('.period-summary'))).toBe(
      'آخر يوم يعمل فيه: الثلاثاء، 26 يناير 2027.',
    );
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(true);
    button(el, 'عمل الكود').click();

    const post = await until(fixture, () => request('POST', `${base}/codes`));
    const sent = post.request.body as { code: string; note: string };
    expect(sent.note).toBe('دفع 1500');
    expect(await checkCode(sent.code, key.publicKey)).toMatchObject({
      version: 2,
      name: 'سنتر النور',
      issued: '2026-12-26',
      expires: '2027-01-26',
      device,
    });
    expect(el.querySelector('.made')).toBeNull();

    post.flush(
      code(9, {
        name: 'سنتر النور',
        issuedOn: '2026-12-26',
        expiresOn: '2027-01-26',
        note: 'دفع 1500',
        code: sent.code,
      }),
    );
    const made = await until(fixture, () => el.querySelector('.made'));
    expect(text(made)).toContain(
      'للعميل سنتر النور، على جهاز K7Q2-M9XH-4TR8-WC3X، حتى 26/01/2027.',
    );
    expect(text(made.querySelector('.code-box'))).toBe(sent.code);
    // The list has it at once, and the form is ready for the next customer.
    expect(text(el.querySelector('.codes tbody tr'))).toContain('سنتر النور');
    expect(text(el.querySelector('.total'))).toBe('1');
    expect(field(el, 'code-name').value).toBe('');
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(false);

    button(made, 'نسخ الكود').click();
    button(made, 'نسخ رسالة للعميل').click();
    await until(fixture, () => copied.length === 2);
    expect(copied[0]).toBe(sent.code);
    expect(copied[1]).toContain(`${sent.code}\n`);
    expect(copied[1]).toContain('والصق الكود في خانة «كود التفعيل»');
    await until(fixture, () => text(made.querySelector('.copy-code')) === 'تم النسخ');
  });

  it('makes a code for any device with no end only when both are chosen', async () => {
    const { fixture, el } = await unlocked();
    type(field(el, 'code-name'), 'تجربة');
    el.querySelector<HTMLInputElement>('input[type=radio][value=any]')!.click();
    const period = el.querySelector<HTMLSelectElement>('#code-period')!;
    period.value = 'none';
    period.dispatchEvent(new Event('change'));
    await fixture.whenStable();
    expect(field(el, 'code-device')).toBeNull();
    expect(text(el.querySelector('.period-summary'))).toBe('الكود لا ينتهي.');
    button(el, 'عمل الكود').click();
    const post = await until(fixture, () => request('POST', `${base}/codes`));
    const sent = post.request.body as { code: string; note: null };
    expect(sent.note).toBeNull();
    expect(await checkCode(sent.code, key.publicKey)).toMatchObject({
      device: null,
      expires: null,
    });
    post.flush(code(3, { device: null, expiresOn: null, code: sent.code }));
    const made = await until(fixture, () => el.querySelector('.made'));
    expect(text(made)).toContain('على أي جهاز، بلا نهاية.');
  });

  it('asks for a name, a whole device number and a date before signing', async () => {
    const { fixture, el } = await unlocked();
    const period = el.querySelector<HTMLSelectElement>('#code-period')!;
    period.value = 'date';
    period.dispatchEvent(new Event('change'));
    button(el, 'عمل الكود').click();
    await fixture.whenStable();
    expect(errors(el)).toEqual(Array(3).fill('هذا الحقل مطلوب.'));

    type(field(el, 'code-name'), 'سنتر');
    type(field(el, 'code-device'), 'K7Q2-M9XH-4TR8-WC3Y');
    type(field(el, 'code-until'), '15/02/2027');
    button(el, 'عمل الكود').click();
    await fixture.whenStable();
    expect(errors(el)).toEqual([
      'رقم الجهاز ناقص أو فيه حرف خطأ. اكتبه كما يظهر عند العميل: 16 حرفًا ورقمًا.',
    ]);

    type(field(el, 'code-device'), 'K7Q2-M9XH-4TR8-WC3X');
    button(el, 'عمل الكود').click();
    const post = await until(fixture, () => request('POST', `${base}/codes`));
    const { code: sent } = post.request.body as { code: string };
    expect(await checkCode(sent, key.publicKey)).toMatchObject({ expires: '2027-02-15' });
    // Not kept: nothing to send the customer, and what was typed stays.
    post.flush(null, { status: 500, statusText: 'Server Error' });
    await until(fixture, () => el.querySelector('.new-code .status.error'));
    expect(el.querySelector('.made')).toBeNull();
    expect(field(el, 'code-name').value).toBe('سنتر');
  });

  // ---- The list --------------------------------------------------------------------------------

  it('lists the codes with how they stand, and finds one by name, note or device', async () => {
    const list = [
      code(1, { name: 'سنتر النور', note: 'دفع كاش' }),
      code(2, { name: 'سنتر الهدى', expiresOn: '2027-01-09', device: 'ABCDEFGHJKMNPQRS' }),
      code(3, { name: 'سنتر قديم', expiresOn: '2026-12-25', device: null }),
      code(4, { name: 'تجربة', expiresOn: null, device: null }),
    ];
    const { fixture, el } = await open({}, { codes: list, total: 4 });
    const rows = () => Array.from(el.querySelectorAll('.codes tbody tr'));
    const cell = (row: Element, n: number) => text(row.querySelectorAll('td')[n]);
    expect(rows().map((r) => [cell(r, 1), cell(r, 2), cell(r, 3)])).toEqual([
      ['سنتر النور', 'K7Q2-M9XH-4TR8-WC3X', 'حتى 30/06/2027'],
      ['سنتر الهدى', 'ABCD-EFGH-JKMN-PQRS', 'حتى 09/01/2027 ينتهي قريبًا'],
      ['سنتر قديم', 'أي جهاز', 'حتى 25/12/2026 انتهى'],
      ['تجربة', 'أي جهاز', 'بلا نهاية'],
    ]);

    const search = el.querySelector<HTMLInputElement>('input[type=search]')!;
    for (const [query, ids] of [
      ['الهدى', ['2']],
      ['كاش', ['1']],
      ['k7q2-m9', ['1']],
      ['لا أحد', [undefined]],
    ] as const) {
      type(search, query);
      await fixture.whenStable();
      expect(rows().map((r) => r.getAttribute('data-code') ?? undefined)).toEqual(ids);
    }
    expect(text(rows()[0])).toBe('لا توجد أكواد بهذا البحث.');

    type(search, '');
    await fixture.whenStable();
    button(rows()[3], 'نسخ الكود').click();
    await until(fixture, () => copied.length === 1);
    expect(copied).toEqual(['EC1.code4.x']);
  });

  it('shows a long list in parts', async () => {
    const list = Array.from({ length: 120 }, (_, i) => code(i + 1));
    const { fixture, el } = await open({}, { codes: list, total: 120 });
    const count = () => el.querySelectorAll('.codes tbody tr').length;
    expect(count()).toBe(50);
    button(el, 'عرض المزيد').click();
    await fixture.whenStable();
    button(el, 'عرض المزيد').click();
    await fixture.whenStable();
    expect(count()).toBe(120);
    expect(button(el, 'عرض المزيد')).toBeUndefined();
  });

  it('takes in the log of the local tools, then reads the list again', async () => {
    const { fixture, el } = await open();
    const log = [
      JSON.stringify({
        at: '2026-12-20T09:00:00.000Z',
        v: 2,
        name: 'أ',
        note: 'كاش',
        code: 'EC1.a.b',
      }),
      '{"broken',
      JSON.stringify({ name: 'ب', code: 'EC1.c.d', at: 'yesterday' }),
      '',
    ].join('\r\n');
    pick(el, 'codes-log', new File([log], 'issued.jsonl'));
    const post = await until(fixture, () => request('POST', `${base}/codes/import`));
    expect(post.request.body).toEqual({
      codes: [
        { code: 'EC1.a.b', note: 'كاش', at: '2026-12-20T09:00:00.000Z' },
        { code: 'EC1.c.d', note: null, at: null },
      ],
    });
    post.flush({ added: 1, known: 1, refused: 0 });
    const again = await until(fixture, () => request('GET', `${base}/codes`));
    again.flush({ codes: [code(5)], total: 1 });
    await fixture.whenStable();
    expect(text(el.querySelector('app-offline-codes .status.success'))).toBe(
      'أُضيف: كود واحد. موجود من قبل: كود واحد. لم يُقبل لأنه ليس كودًا بمفتاحك: كود واحد.',
    );
    expect(el.querySelectorAll('.codes tbody tr').length).toBe(1);
  });

  // ---- The file customers get ------------------------------------------------------------------

  it('offers the file for download, and asks before a new version takes its place', async () => {
    vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:x');
    vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => undefined);
    const names: string[] = [];
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (
      this: HTMLAnchorElement,
    ) {
      names.push(this.download);
    });
    const { fixture, el } = await open({ package: zip });
    const card = el.querySelector('app-offline-package')!;
    expect(text(card.querySelector('dl'))).toContain(
      'EduCore-Offline-2026-12-26.zip، 1.3 ميجابايت',
    );
    button(card, 'تنزيل الملف').click();
    http.expectOne(`${base}/package`).flush(new Blob(['zip']), {
      headers: { 'Content-Disposition': `attachment; filename="${zip.fileName}"` },
    });
    await until(fixture, () => names.length === 1);
    expect(names).toEqual([zip.fileName]);

    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(false);
    const next = new File(['new'], 'EduCore-Offline-2027-01-05.zip');
    pick(el, 'package-file', next);
    await fixture.whenStable();
    expect(ask).toHaveBeenCalledOnce();

    ask.mockResolvedValue(true);
    pick(el, 'package-file', next);
    const put = await until(fixture, () => request('PUT', `${base}/package`));
    expect(((put.request.body as FormData).get('file') as File).name).toBe(next.name);
    put.flush(overview({ package: { ...zip, fileName: next.name } }));
    await until(fixture, () => card.querySelector('.status.success'));
    expect(text(card.querySelector('dl'))).toContain(next.name);
  });

  it('uploads the first file without asking, and says why one is refused', async () => {
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask');
    const { fixture, el } = await open();
    const card = el.querySelector('app-offline-package')!;
    expect(text(card)).toContain('لم يُرفع ملف البرنامج بعد.');
    pick(el, 'package-file', new File(['x'], 'photos.zip'));
    const put = await until(fixture, () => request('PUT', `${base}/package`));
    expect(ask).not.toHaveBeenCalled();
    put.flush({ errors: { file: ['unsafe_package'] } }, { status: 400, statusText: 'Bad Request' });
    const alert = await until(fixture, () => card.querySelector('.status.error'));
    expect(text(alert)).toBe('لم يُرفع الملف لأن بداخله مفتاحًا أو بيانات لا يصح أن تصل للعملاء.');
  });

  // ---- Checking a code -------------------------------------------------------------------------

  it('reads a pasted code, and says when it is not one of the seller’s', async () => {
    const { fixture, el } = await open();
    const card = el.querySelector('app-offline-check')!;
    const signing = (await importKeyFile(key.pem, key.publicKey))!.key;
    const terms = { name: 'سنتر النور', issued: '2026-11-01', expires: '2026-12-25', device };
    const box = card.querySelector('textarea')!;
    box.value = `${await issueCode(signing, terms)}\n`;
    button(card, 'فحص الكود').click();
    const facts = await until(fixture, () => card.querySelector('dl'));
    expect(Array.from(facts.querySelectorAll('dd')).map(text)).toEqual([
      'سنتر النور',
      '01/11/2026',
      'K7Q2-M9XH-4TR8-WC3X',
      'انتهى بعد يوم 25/12/2026',
    ]);

    box.value = 'EC1.abc.def';
    button(card, 'فحص الكود').click();
    const problem = await until(fixture, () => card.querySelector('.status.error'));
    expect(text(problem)).toContain('هذا الكود غير صحيح');
    expect(card.querySelector('dl')).toBeNull();
  });
});
