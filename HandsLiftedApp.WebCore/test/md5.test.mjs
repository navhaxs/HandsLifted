import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash, randomBytes } from 'node:crypto';
import { Md5, md5OfBytes, md5OfBlob } from '../wwwroot/md5.js';

const reference = bytes => createHash('md5').update(bytes).digest('hex');

test('known digests', () => {
  assert.equal(md5OfBytes(new Uint8Array(0)), 'd41d8cd98f00b204e9800998ecf8427e');
  assert.equal(md5OfBytes(new TextEncoder().encode('abc')), '900150983cd24fb0d6963f7d28e17f72');
});

test('matches node:crypto around every padding boundary', () => {
  for (let n = 0; n <= 200; n++) {
    const bytes = randomBytes(n);
    assert.equal(md5OfBytes(bytes), reference(bytes), `length ${n}`);
  }
});

test('feeding the bytes in odd-sized chunks gives the same digest', () => {
  const bytes = randomBytes(10_000);
  const hash = new Md5();
  for (let i = 0, step = 1; i < bytes.length; i += step, step = (step * 7 + 3) % 211 + 1) hash.update(bytes.subarray(i, i + step));
  assert.equal(hash.hex(), reference(bytes));
});

test('a large blob is hashed from its stream', async () => {
  const bytes = randomBytes(3_000_000);
  const seen = [];
  assert.equal(await md5OfBlob(new Blob([bytes]), f => seen.push(f)), reference(bytes));
  assert.equal(seen.at(-1), 1);
});
