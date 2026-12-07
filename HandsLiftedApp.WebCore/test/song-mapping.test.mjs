import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { songFromEditor, editorFromSong, blocksOf } from '../wwwroot/song-mapping.js';

const sample = JSON.parse(readFileSync(new URL('../../HandsLiftedApp.Portal.Tests/Samples/song.json', import.meta.url), 'utf8'));
let n = 0;
const newId = () => `00000000-0000-0000-0000-${String(++n).padStart(12, '0')}`;

test('blank lines split stanzas', () => {
  assert.deepEqual(blocksOf('a\nb\n\n\n  c  \n\n'), ['a\nb', 'c']);
});

test('loading a record gives one block per stanza', () => {
  const e = editorFromSong(sample);
  assert.equal(e.title, 'Amazing Grace');
  assert.equal(e.lyrics, 'Amazing grace\nHow sweet the sound\n\nMy chains are gone');
});

test('a new song gets ids, version 0 and a Standard arrangement', () => {
  const r = songFromEditor({ title: 'T', copyright: '', lyrics: 'one\n\ntwo' }, null, null, newId);
  assert.equal(r.meta.version, 0);
  assert.equal(r.stanzas.length, 2);
  assert.deepEqual(r.arrangements, { Standard: r.stanzas.map(s => s.id) });
  assert.deepEqual(r.arrangement, r.stanzas.map(s => s.id));
  assert.equal(r.themeId, '00000000-0000-0000-0000-000000000000');
});

test('editing text without adding stanzas keeps ids, names, colours and arrangements exactly', () => {
  const e = editorFromSong(sample);
  const r = songFromEditor({ ...e, lyrics: e.lyrics.replace('chains', 'chain') }, sample, null, newId);
  assert.deepEqual(r.stanzas.map(s => [s.id, s.name, s.colour]), sample.stanzas.map(s => [s.id, s.name, s.colour]));
  assert.equal(r.stanzas[1].lyrics, 'My chain are gone');
  assert.deepEqual(r.arrangements, sample.arrangements);
  assert.deepEqual(r.arrangement, sample.arrangement);
  assert.equal(r.meta.id, sample.meta.id);
  assert.equal(r.meta.version, sample.meta.version, 'version stays the one loaded: it is the concurrency token');
  assert.equal(r.addedByANewerServer, 42, 'unknown fields survive a round trip');
});

test('adding a stanza rebuilds Standard and keeps other arrangements valid', () => {
  const e = editorFromSong(sample);
  const r = songFromEditor({ ...e, lyrics: e.lyrics + '\n\nBridge' }, sample, null, newId);
  assert.equal(r.stanzas.length, 3);
  assert.deepEqual(r.stanzas.slice(0, 2).map(s => s.id), sample.stanzas.map(s => s.id));
  assert.equal(r.stanzas[2].name, 'Verse 3');
  assert.deepEqual(r.arrangements.Standard, r.stanzas.map(s => s.id));
  assert.deepEqual(r.arrangements.Special, sample.arrangements.Special);
});

test('removing a stanza drops it from every arrangement', () => {
  const r = songFromEditor({ title: 'x', copyright: '', lyrics: 'Amazing grace\nHow sweet the sound' }, sample, null, newId);
  assert.equal(r.stanzas.length, 1);
  const only = sample.stanzas[0].id;
  assert.deepEqual(r.arrangements, { Standard: [only], Special: [only] });
  assert.deepEqual(r.arrangement, [only]);
});

test('a library theme id is applied, otherwise the previous one is kept', () => {
  assert.equal(songFromEditor({ title: 't', copyright: '', lyrics: 'a' }, sample, 'abc', newId).themeId, 'abc');
  assert.equal(songFromEditor({ title: 't', copyright: '', lyrics: 'a' }, sample, null, newId).themeId, sample.themeId);
});

test('a stanza inserted before an unchanged one does not take its id', () => {
  const [a, b] = sample.stanzas;
  const r = songFromEditor({ title: 'x', copyright: '', lyrics: `new first\n\n${a.lyrics}\n\n${b.lyrics}` }, sample, null, newId);
  assert.equal(r.stanzas.length, 3);
  assert.equal(r.stanzas[1].id, a.id);
  assert.equal(r.stanzas[2].id, b.id);
  assert.ok(![a.id, b.id].includes(r.stanzas[0].id));
});

test('moved stanzas keep their ids and name; the arrangement is rebuilt in the new order', () => {
  const [a, b] = sample.stanzas;
  const r = songFromEditor({ title: 'x', copyright: '', lyrics: `${b.lyrics}\n\n${a.lyrics}` }, sample, null, newId);
  assert.deepEqual(r.stanzas.map(s => s.id), [b.id, a.id]);
  assert.deepEqual(r.stanzas.map(s => s.name), [b.name, a.name]);
  assert.deepEqual(r.arrangements.Standard, [b.id, a.id]);
});

test('an edited stanza next to unchanged ones keeps its own id', () => {
  const [a, b] = sample.stanzas;
  const r = songFromEditor({ title: 'x', copyright: '', lyrics: `${a.lyrics}\n\nMy chains are GONE` }, sample, null, newId);
  assert.deepEqual(r.stanzas.map(s => s.id), [a.id, b.id]);
});
