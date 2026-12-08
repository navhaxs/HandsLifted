import { test } from 'node:test';
import assert from 'node:assert/strict';
import { uuid } from '../wwwroot/uuid.js';

const V4 = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/;

test('uuid works where crypto.randomUUID is missing (plain http:// pages)', () => {
  const real = crypto.randomUUID;
  Object.defineProperty(crypto, 'randomUUID', { value: undefined, configurable: true });
  try {
    const ids = new Set(Array.from({ length: 200 }, uuid));
    assert.equal(ids.size, 200);
    for (const id of ids) assert.match(id, V4);
  } finally {
    Object.defineProperty(crypto, 'randomUUID', { value: real, configurable: true });
  }
});

test('uuid uses randomUUID when the page has it', () => assert.match(uuid(), V4));
