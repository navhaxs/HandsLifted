import { test } from 'node:test';
import assert from 'node:assert/strict';
import { pushWithMerge, choicesFrom } from '../wwwroot/merge-flow.js';

const rec = (v, text) => ({ meta: { id: 'a', version: v }, title: text });
const rejected = (v, text) => ({ outcome: 'Rejected', serverCopy: { meta: { version: v }, data: rec(v, text) } });

// a merge that takes title from whichever side is chosen, so the flow's plumbing is what is under test
const fakeMerge = calls => async (kind, base, mine, theirs, choices) => {
  calls.push({ kind, base: base.title, mine: mine.title, theirs: theirs.title, choices });
  if (mine.title === theirs.title || base.title === mine.title || base.title === theirs.title || choices)
    return { merged: rec(0, choices?.title === 'theirs' || base.title === mine.title ? theirs.title : mine.title), conflicts: [], tookTheirs: ['title'], keptMine: [] };
  return { merged: null, conflicts: [{ key: 'title', label: 'Title', mine: mine.title, theirs: theirs.title }], tookTheirs: [], keptMine: [] };
};

test('an accepted push needs no merge', async () => {
  const r = await pushWithMerge({ push: async () => ({ outcome: 'Accepted', newVersion: 4 }), merge: () => assert.fail(), ask: () => assert.fail() }, 'songs', 'song', rec(3, 'x'), 3, rec(3, 'x'));
  assert.deepEqual([r.ok, r.version, r.merged], [true, 4, false]);
});

test('a clean merge is pushed with the server version', async () => {
  const pushes = [], calls = [];
  const push = async (c, r, v) => { pushes.push([r.title, v]); return v === 5 ? { outcome: 'Accepted', newVersion: 6 } : rejected(5, 'base'); };
  const r = await pushWithMerge({ push, merge: fakeMerge(calls), ask: () => assert.fail() }, 'songs', 'song', rec(3, 'mine'), 3, rec(3, 'base'));
  assert.equal(r.ok, true);
  assert.equal(r.merged, true);
  assert.equal(r.version, 6);
  assert.equal(pushes[0][1], 3);
  assert.equal(pushes[1][1], 5);
  assert.match(r.notes[0], /took the other version's title/);
});

test('a clash is put to the person and their choice is merged', async () => {
  const calls = [];
  let first = true;
  const push = async (c, r, v) => { if (first) { first = false; return rejected(5, 'theirs'); } return { outcome: 'Accepted', newVersion: 6 }; };
  const ask = async conflicts => { assert.equal(conflicts[0].key, 'title'); return { title: 'theirs' }; };
  const r = await pushWithMerge({ push, merge: fakeMerge(calls), ask }, 'songs', 'song', rec(3, 'mine'), 3, rec(3, 'base2'));
  assert.equal(r.ok, true);
  assert.equal(r.record.title, 'theirs');
  assert.deepEqual(calls.at(-1).choices, { title: 'theirs' });
});

test('cancelling the dialog saves nothing', async () => {
  const push = async () => rejected(5, 'theirs');
  const r = await pushWithMerge({ push, merge: fakeMerge([]), ask: async () => null }, 'songs', 'song', rec(3, 'mine'), 3, rec(3, 'base2'));
  assert.deepEqual([r.ok, r.cancelled], [false, true]);
});

test('without a base the caller is told to offer an overwrite', async () => {
  const r = await pushWithMerge({ push: async () => rejected(5, 'theirs'), merge: () => assert.fail(), ask: () => assert.fail() }, 'songs', 'song', rec(0, 'mine'), 0, null);
  assert.equal(r.noBase, true);
  assert.equal(r.serverCopy.meta.version, 5);
});

test('a rejection with no server copy is reported as is', async () => {
  const r = await pushWithMerge({ push: async () => ({ outcome: 'Rejected', message: 'Not allowed' }), merge: () => assert.fail(), ask: () => assert.fail() }, 'songs', 'song', rec(3, 'm'), 3, rec(3, 'b'));
  assert.deepEqual([r.ok, r.message], [false, 'Not allowed']);
});

test('someone saving again meanwhile is merged again, then it gives up', async () => {
  let v = 5;
  const push = async () => rejected(v++, 'base');
  const r = await pushWithMerge({ push, merge: fakeMerge([]), ask: () => assert.fail() }, 'songs', 'song', rec(3, 'mine'), 3, rec(3, 'base'), 3);
  assert.equal(r.ok, false);
  assert.match(r.message, /kept changing/);
});

test('choicesFrom defaults to mine', () => {
  assert.deepEqual(choicesFrom([{ key: 'a' }, { key: 'b' }], k => (k === 'b' ? 'theirs' : undefined)), { a: 'mine', b: 'theirs' });
});
