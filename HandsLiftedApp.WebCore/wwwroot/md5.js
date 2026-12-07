// Incremental MD5 over bytes (Web Crypto has no MD5, and the portal contract's MediaRef.Md5 is MD5 because Google Drive reports it).
// Feed chunks with update(), so a large file is hashed from file.stream() without being held in memory. Tested against node:crypto.
const S = [7, 12, 17, 22, 5, 9, 14, 20, 4, 11, 16, 23, 6, 10, 15, 21];
const K = Uint32Array.from({ length: 64 }, (_, i) => Math.floor(Math.abs(Math.sin(i + 1)) * 4294967296));

export class Md5 {
  #state = Uint32Array.of(0x67452301, 0xefcdab89, 0x98badcfe, 0x10325476);
  #block = new Uint8Array(64);
  #filled = 0;
  #length = 0; // bytes so far
  #words = new Uint32Array(16);

  update(bytes) {
    this.#length += bytes.length;
    let i = 0;
    while (i < bytes.length) {
      const take = Math.min(64 - this.#filled, bytes.length - i);
      this.#block.set(bytes.subarray(i, i + take), this.#filled);
      this.#filled += take; i += take;
      if (this.#filled === 64) { this.#compress(this.#block); this.#filled = 0; }
    }
    return this;
  }

  /** The digest as 32 lowercase hex characters. The hasher cannot be used after this. */
  hex() {
    const bits = this.#length * 8;
    const pad = new Uint8Array(((this.#filled < 56 ? 56 : 120) - this.#filled) + 8);
    pad[0] = 0x80;
    const view = new DataView(pad.buffer);
    view.setUint32(pad.length - 8, bits >>> 0, true);
    view.setUint32(pad.length - 4, Math.floor(bits / 4294967296), true);
    const length = this.#length;
    this.update(pad);
    this.#length = length;
    const out = new Uint8Array(16);
    new DataView(out.buffer).setUint32(0, this.#state[0], true);
    new DataView(out.buffer).setUint32(4, this.#state[1], true);
    new DataView(out.buffer).setUint32(8, this.#state[2], true);
    new DataView(out.buffer).setUint32(12, this.#state[3], true);
    return [...out].map(b => b.toString(16).padStart(2, '0')).join('');
  }

  #compress(block) {
    const w = this.#words;
    for (let i = 0; i < 16; i++) w[i] = block[i * 4] | (block[i * 4 + 1] << 8) | (block[i * 4 + 2] << 16) | (block[i * 4 + 3] << 24);
    let [a, b, c, d] = this.#state;
    for (let i = 0; i < 64; i++) {
      let f, g;
      if (i < 16) { f = (b & c) | (~b & d); g = i; }
      else if (i < 32) { f = (d & b) | (~d & c); g = (5 * i + 1) % 16; }
      else if (i < 48) { f = b ^ c ^ d; g = (3 * i + 5) % 16; }
      else { f = c ^ (b | ~d); g = (7 * i) % 16; }
      const sum = (a + f + K[i] + w[g]) | 0;
      const shift = S[(i >> 4) * 4 + (i % 4)];
      a = d; d = c; c = b;
      b = (b + ((sum << shift) | (sum >>> (32 - shift)))) | 0;
    }
    this.#state[0] += a; this.#state[1] += b; this.#state[2] += c; this.#state[3] += d;
  }
}

/** MD5 of a Blob/File, read in chunks. `onProgress(fraction)` is optional. */
export async function md5OfBlob(blob, onProgress) {
  const hash = new Md5();
  const reader = blob.stream().getReader();
  let done = 0;
  for (;;) {
    const { value, done: end } = await reader.read();
    if (end) break;
    hash.update(value);
    done += value.length;
    onProgress?.(blob.size ? done / blob.size : 1);
  }
  return hash.hex();
}

export const md5OfBytes = bytes => new Md5().update(bytes).hex();
