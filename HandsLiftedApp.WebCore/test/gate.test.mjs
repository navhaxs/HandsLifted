import { test } from 'node:test';
import assert from 'node:assert/strict';
import { progressText, friendlyError } from '../wwwroot/gate.js';

test('progress lines say what each step is doing', () => {
  assert.equal(progressText('waiting'), 'waiting');
  assert.equal(progressText('loading'), 'loading...');
  assert.equal(progressText('done', '2 songs, 3 themes'), 'done (2 songs, 3 themes)');
  assert.equal(progressText('done'), 'done');
  assert.equal(progressText('failed', 'Server not reachable.'), 'failed: Server not reachable.');
});

test('a network failure reads as "Server not reachable."; other errors keep their message', () => {
  assert.equal(friendlyError(new TypeError('Failed to fetch')), 'Server not reachable.');
  assert.equal(friendlyError(new Error('Not signed in')), 'Not signed in');
  assert.equal(friendlyError('plain'), 'plain');
});
