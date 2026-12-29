// Encrypts everything between this device and the PC with AES-256-GCM. The keys come from the secret in the QR
// code, which never crosses the network, and from a random number of each side. SecureChannel.cs is the other end.
// Browsers only offer their own encryption on https pages, so this uses the audited noble-ciphers library.
import { gcm } from '/vendor/noble-ciphers/aes.js';
import { hmac, unhex } from '/crypto.js';

const BLOCK = 64;

function nonce(count) {
  const bytes = new Uint8Array(12);
  const view = new DataView(bytes.buffer);
  view.setUint32(4, Math.floor(count / 2 ** 32));
  view.setUint32(8, count % 2 ** 32);
  return bytes;
}

export class Channel {
  constructor(deviceKey, pcNonce, deviceNonce) {
    const key = way => unhex(hmac(unhex(deviceKey), `offhand-${way}:${pcNonce}:${deviceNonce}`));
    this.toPc = key('to-pc');
    this.toDevice = key('to-device');
    this.sent = this.received = 0;
  }

  seal(message) {
    const json = new TextEncoder().encode(JSON.stringify(message));
    const plain = new Uint8Array((Math.floor(json.length / BLOCK) + 1) * BLOCK).fill(32); // spaces hide the real length
    plain.set(json);
    return gcm(this.toPc, nonce(this.sent++)).encrypt(plain);
  }

  /** The next message from the PC, or null when it was not made by our PC or was changed on the way. */
  open(box) {
    let plain;
    try { plain = gcm(this.toDevice, nonce(this.received)).decrypt(new Uint8Array(box)); } catch { return null; }
    this.received++;
    return JSON.parse(new TextDecoder().decode(plain));
  }
}
