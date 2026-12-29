// SHA-256 and HMAC. Browsers only offer their own version on https pages, and the deck is served over
// plain http on the local network.

const K = new Uint32Array(64);
const H0 = new Uint32Array(8);
{
  const frac = x => ((x - Math.floor(x)) * 2 ** 32) | 0;
  let n = 0;
  for (let i = 2; n < 64; i++) {
    let prime = true;
    for (let f = 2; f * f <= i; f++) if (i % f === 0) { prime = false; break; }
    if (!prime) continue;
    if (n < 8) H0[n] = frac(Math.sqrt(i));
    K[n++] = frac(Math.cbrt(i));
  }
}

export function sha256(bytes) {
  const length = bytes.length;
  const data = new Uint8Array(((length + 72) >> 6) << 6);
  data.set(bytes);
  data[length] = 0x80;
  const view = new DataView(data.buffer);
  view.setUint32(data.length - 8, Math.floor(length / 2 ** 29));
  view.setUint32(data.length - 4, length << 3);
  const h = Uint32Array.from(H0);
  const w = new Uint32Array(64);
  const rot = (x, n) => (x >>> n) | (x << (32 - n));
  for (let block = 0; block < data.length; block += 64) {
    for (let i = 0; i < 16; i++) w[i] = view.getUint32(block + i * 4);
    for (let i = 16; i < 64; i++) {
      const a = w[i - 15], b = w[i - 2];
      w[i] = w[i - 16] + (rot(a, 7) ^ rot(a, 18) ^ (a >>> 3)) + w[i - 7] + (rot(b, 17) ^ rot(b, 19) ^ (b >>> 10));
    }
    const s = Uint32Array.from(h);
    for (let i = 0; i < 64; i++) {
      const t1 = (s[7] + (rot(s[4], 6) ^ rot(s[4], 11) ^ rot(s[4], 25)) + ((s[4] & s[5]) ^ (~s[4] & s[6])) + K[i] + w[i]) | 0;
      const t2 = ((rot(s[0], 2) ^ rot(s[0], 13) ^ rot(s[0], 22)) + ((s[0] & s[1]) ^ (s[0] & s[2]) ^ (s[1] & s[2]))) | 0;
      s.copyWithin(1, 0, 7);
      s[4] += t1;
      s[0] = t1 + t2;
    }
    for (let i = 0; i < 8; i++) h[i] += s[i];
  }
  const out = new Uint8Array(32);
  const outView = new DataView(out.buffer);
  h.forEach((v, i) => outView.setUint32(i * 4, v));
  return out;
}

const utf8 = text => new TextEncoder().encode(text);
export const hex = bytes => Array.from(bytes, b => b.toString(16).padStart(2, '0')).join('');
export const unhex = text => Uint8Array.from(text.match(/../g) ?? [], b => parseInt(b, 16));

export function hmac(key, message) {
  let k = typeof key === 'string' ? utf8(key) : key;
  if (k.length > 64) k = sha256(k);
  const block = new Uint8Array(64);
  block.set(k);
  const m = utf8(message);
  const inner = new Uint8Array(64 + m.length);
  inner.set(block.map(b => b ^ 0x36));
  inner.set(m, 64);
  const outer = new Uint8Array(96);
  outer.set(block.map(b => b ^ 0x5c));
  outer.set(sha256(inner), 64);
  return hex(sha256(outer));
}

export const randomHex = n => hex(crypto.getRandomValues(new Uint8Array(n)));
