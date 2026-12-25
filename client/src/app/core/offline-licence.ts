import { formatDate } from '../shared/format';
import { isIsoDate } from '../shared/clock';

/**
 * Activation codes of the offline copy, made and checked in the browser with WebCrypto, as the
 * copy itself checks them (`src/app/core/license.ts` in the offline repo). The server checks a code
 * again before it keeps it (`OfflineCodeReader`), so a change here goes there too.
 *
 * A code is `EC1.<payload>.<signature>`: the payload is JSON, `{ v, id, name, issued, expires?,
 * device? }`, and the signature ECDSA P-256 over it with the seller's private key. That key is kept
 * on the site only sealed with the seller's passphrase; it is opened here and never sent.
 */

/** The public half of the seller's key, base64url as in a JWK. It checks codes and cannot make them. */
export interface OfflinePublicKey {
  x: string;
  y: string;
}

/** The private key sealed with a passphrase (AES-GCM under PBKDF2-SHA256); base64 values. */
export interface SealedKey {
  iterations: number;
  salt: string;
  iv: string;
  cipher: string;
}

/** What is sent to be kept: the sealed key and proof that the sender holds the right one. */
export interface SealedKeyInput extends SealedKey {
  proof: string;
}

/** The private key as its file gave it: `key` signs, `pkcs8` is only for sealing it. */
export interface KeyFile {
  key: CryptoKey;
  pkcs8: Uint8Array<ArrayBuffer>;
}

/** Who a code is for and on what terms. Null device: any; null expires: no end. */
export interface OfflineTerms {
  name: string;
  /** yyyy-MM-dd */
  issued: string;
  /** The last day the code works, by the customer's own calendar. */
  expires: string | null;
  /** 16 symbols, no dashes. */
  device: string | null;
}

export interface OfflineLicence extends OfflineTerms {
  version: 1 | 2;
  id: string;
}

export const customerNameMax = 120;
export const noteMax = 300;
export const passphraseMin = 12;

const prefix = 'EC1';
const signing = { name: 'ECDSA', hash: 'SHA-256' };
const curve = { name: 'ECDSA', namedCurve: 'P-256' };
/** The least the server takes; about half a second on a laptop, for each guess too. */
const sealingRounds = 600_000;

/** False where the browser hides WebCrypto: a page opened without https. */
export function canSign(): boolean {
  return typeof crypto !== 'undefined' && !!crypto.subtle;
}

// ---- Codes -------------------------------------------------------------------------------------

/** Signs a new code. The order of the fields is the one the seller's other tools write. */
export async function issueCode(key: CryptoKey, terms: OfflineTerms): Promise<string> {
  const payload = {
    v: 2,
    id: crypto.randomUUID(),
    name: terms.name,
    issued: terms.issued,
    ...(terms.expires ? { expires: terms.expires } : {}),
    ...(terms.device ? { device: terms.device } : {}),
  };
  const data = new TextEncoder().encode(JSON.stringify(payload));
  const signature = new Uint8Array(await crypto.subtle.sign(signing, key, data));
  return `${prefix}.${toBase64Url(data)}.${toBase64Url(signature)}`;
}

/** The terms of a code the seller's key signed; null for anything else. */
export async function checkCode(
  code: string,
  publicKey: OfflinePublicKey,
): Promise<OfflineLicence | null> {
  const parts = code.replace(/\s+/g, '').split('.');
  if (parts.length !== 3 || parts[0] !== prefix) {
    return null;
  }
  try {
    const data = fromBase64(parts[1]);
    const key = await importPublicKey(publicKey);
    return (await crypto.subtle.verify(signing, key, fromBase64(parts[2]), data))
      ? toLicence(JSON.parse(new TextDecoder().decode(data)))
      : null;
  } catch {
    return null;
  }
}

/** Version 1 codes have no last day and no device; a later version is not half-read. */
function toLicence(payload: unknown): OfflineLicence | null {
  const p = (payload ?? {}) as Record<string, unknown>;
  const text = (value: unknown) => (typeof value === 'string' && value.trim() ? value : null);
  const version = p['v'];
  const [id, name, issued] = [text(p['id']), text(p['name']), text(p['issued'])];
  if ((version !== 1 && version !== 2) || !id || !name || !issued || !isIsoDate(issued)) {
    return null;
  }
  const expires = version === 2 ? text(p['expires']) : null;
  const device = version === 2 ? text(p['device']) : null;
  if ((expires && !isIsoDate(expires)) || (device && !isDeviceId(device))) {
    return null;
  }
  return { version, id, name, issued, expires, device };
}

/** What to send the customer with the code; the same words as the seller's local window. */
export function customerMessage(terms: OfflineTerms, code: string): string {
  return [
    'مرحبًا،',
    `هذا كود تفعيل البرنامج الخاص بـ ${terms.name}:`,
    '',
    code,
    '',
    'طريقة التفعيل: افتح البرنامج، والصق الكود في خانة «كود التفعيل»، ثم اضغط «تفعيل».',
    terms.device
      ? `يعمل هذا الكود على جهاز واحد فقط، رقمه ${formatDeviceId(terms.device)}.`
      : 'يعمل هذا الكود على أي جهاز.',
    terms.expires ? `وهو صالح حتى يوم ${formatDate(terms.expires)}.` : 'وهو صالح بلا مدة انتهاء.',
  ].join('\n');
}

// ---- The seller's key --------------------------------------------------------------------------

/** Reads the private key's file (PKCS #8 PEM); null when it is not the key the copies trust. */
export async function importKeyFile(
  pem: string,
  publicKey: OfflinePublicKey,
): Promise<KeyFile | null> {
  const body = /-----BEGIN PRIVATE KEY-----([\s\S]+?)-----END PRIVATE KEY-----/.exec(pem)?.[1];
  if (!body) {
    return null;
  }
  try {
    const pkcs8 = fromBase64(body.replace(/\s+/g, ''));
    const key = await importPrivateKey(pkcs8, publicKey);
    return key && { key, pkcs8 };
  } catch {
    return null;
  }
}

/** Seals the key with a passphrase, with the proof the server asks for. */
export async function sealKey(
  file: KeyFile,
  passphrase: string,
  iterations = sealingRounds,
): Promise<SealedKeyInput> {
  const salt = crypto.getRandomValues(new Uint8Array(16));
  const iv = crypto.getRandomValues(new Uint8Array(12));
  const sealing = await sealingKey(passphrase, salt, iterations);
  const cipher = new Uint8Array(
    await crypto.subtle.encrypt({ name: 'AES-GCM', iv }, sealing, file.pkcs8),
  );
  const text = `EK1.${iterations}.${toBase64Url(salt)}.${toBase64Url(iv)}.${toBase64Url(cipher)}`;
  const proof = await crypto.subtle.sign(signing, file.key, new TextEncoder().encode(text));
  return {
    iterations,
    salt: toBase64(salt),
    iv: toBase64(iv),
    cipher: toBase64(cipher),
    proof: toBase64(new Uint8Array(proof)),
  };
}

/** Opens the sealed key for signing; null for a wrong passphrase. */
export async function openKey(
  sealed: SealedKey,
  passphrase: string,
  publicKey: OfflinePublicKey,
): Promise<CryptoKey | null> {
  try {
    const sealing = await sealingKey(passphrase, fromBase64(sealed.salt), sealed.iterations);
    const pkcs8 = new Uint8Array(
      await crypto.subtle.decrypt(
        { name: 'AES-GCM', iv: fromBase64(sealed.iv) },
        sealing,
        fromBase64(sealed.cipher),
      ),
    );
    const key = await importPrivateKey(pkcs8, publicKey);
    pkcs8.fill(0);
    return key;
  } catch {
    return null;
  }
}

async function sealingKey(
  passphrase: string,
  salt: Uint8Array<ArrayBuffer>,
  iterations: number,
): Promise<CryptoKey> {
  // One way of writing each letter, whatever keyboard typed it.
  const secret = new TextEncoder().encode(passphrase.normalize('NFKC'));
  const base = await crypto.subtle.importKey('raw', secret, 'PBKDF2', false, ['deriveKey']);
  return crypto.subtle.deriveKey(
    { name: 'PBKDF2', hash: 'SHA-256', salt, iterations },
    base,
    { name: 'AES-GCM', length: 256 },
    false,
    ['encrypt', 'decrypt'],
  );
}

/** The key, unreadable to scripts from here on; null when it is not the public key's other half. */
async function importPrivateKey(
  pkcs8: Uint8Array<ArrayBuffer>,
  publicKey: OfflinePublicKey,
): Promise<CryptoKey | null> {
  const key = await crypto.subtle.importKey('pkcs8', pkcs8, curve, false, ['sign']);
  const challenge = crypto.getRandomValues(new Uint8Array(32));
  const signature = await crypto.subtle.sign(signing, key, challenge);
  const other = await importPublicKey(publicKey);
  return (await crypto.subtle.verify(signing, other, signature, challenge)) ? key : null;
}

function importPublicKey({ x, y }: OfflinePublicKey): Promise<CryptoKey> {
  return crypto.subtle.importKey('jwk', { kty: 'EC', crv: 'P-256', x, y }, curve, false, [
    'verify',
  ]);
}

// ---- Device numbers and dates ------------------------------------------------------------------

/** Crockford's base 32: no I, L, O or U. */
const alphabet = '0123456789ABCDEFGHJKMNPQRSTVWXYZ';
/** Fifteen symbols, then one check symbol. */
const bodyLength = 15;

/** As typed or pasted ("abcd efgh-…") → "ABCDEFGH…", reading O as 0 and I or L as 1. */
export function normalizeDeviceId(text: string): string {
  return text
    .toUpperCase()
    .replace(/[\s-]+/g, '')
    .replace(/O/g, '0')
    .replace(/[IL]/g, '1');
}

/** True for a whole device number whose check symbol matches, so a typo is known before signing. */
export function isDeviceId(text: string): boolean {
  const id = normalizeDeviceId(text);
  return (
    id.length === bodyLength + 1 &&
    [...id].every((symbol) => alphabet.includes(symbol)) &&
    checkSymbolOf(id.slice(0, bodyLength)) === id[bodyLength]
  );
}

/** "ABCDEFGHJKMNPQRS" → "ABCD-EFGH-JKMN-PQRS". */
export function formatDeviceId(id: string): string {
  return id.match(/.{1,4}/g)?.join('-') ?? id;
}

/** Luhn mod 32. */
function checkSymbolOf(body: string): string {
  let factor = 2;
  let sum = 0;
  for (let i = body.length - 1; i >= 0; i--) {
    const product = factor * alphabet.indexOf(body[i]);
    sum += Math.floor(product / 32) + (product % 32);
    factor = factor === 2 ? 1 : 2;
  }
  return alphabet[(32 - (sum % 32)) % 32];
}

/** "2027-01-31" + 1 month → "2027-02-28": the day is kept unless the month is shorter. */
export function addMonths(value: string, months: number): string {
  const [year, month, day] = value.split('-').map(Number);
  const last = new Date(Date.UTC(year, month + months, 0)).getUTCDate();
  return new Date(Date.UTC(year, month - 1 + months, Math.min(day, last)))
    .toISOString()
    .slice(0, 10);
}

// ---- Bytes and text ----------------------------------------------------------------------------

function toBase64(bytes: Uint8Array): string {
  return btoa(Array.from(bytes, (b) => String.fromCharCode(b)).join(''));
}

function toBase64Url(bytes: Uint8Array): string {
  return toBase64(bytes).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

/** Either kind of base64, padded or not. */
function fromBase64(text: string): Uint8Array<ArrayBuffer> {
  const base64 = text.replace(/-/g, '+').replace(/_/g, '/').replace(/=+$/, '');
  const binary = atob(base64 + '='.repeat((4 - (base64.length % 4)) % 4));
  return Uint8Array.from(binary, (c) => c.charCodeAt(0));
}
