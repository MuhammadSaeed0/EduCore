import { OfflinePublicKey } from '../core/offline-licence';

/** A throw-away seller's key for the offline copy's activation codes, in the forms the page meets. */
export interface TestKey {
  publicKey: OfflinePublicKey;
  /** The private key's file, as the seller's tools write it. */
  pem: string;
  /** Whether this key signed the text (the signature in base64). */
  verify(text: string, signature: string): Promise<boolean>;
}

export async function makeTestKey(): Promise<TestKey> {
  const pair = await crypto.subtle.generateKey({ name: 'ECDSA', namedCurve: 'P-256' }, true, [
    'sign',
    'verify',
  ]);
  const jwk = await crypto.subtle.exportKey('jwk', pair.publicKey);
  const pkcs8 = new Uint8Array(await crypto.subtle.exportKey('pkcs8', pair.privateKey));
  const lines = btoa(String.fromCharCode(...pkcs8)).match(/.{1,64}/g)!;
  return {
    publicKey: { x: jwk.x!, y: jwk.y! },
    pem: `-----BEGIN PRIVATE KEY-----\n${lines.join('\n')}\n-----END PRIVATE KEY-----\n`,
    verify: (text, signature) =>
      crypto.subtle.verify(
        { name: 'ECDSA', hash: 'SHA-256' },
        pair.publicKey,
        Uint8Array.from(atob(signature), (c) => c.charCodeAt(0)),
        new TextEncoder().encode(text),
      ),
  };
}
