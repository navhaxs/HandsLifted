import test from 'node:test';
import assert from 'node:assert/strict';
import { newPlan, addSlot, removeSlot, moveSlot, orderedSlots, setSlotSong, syncStatus, summarize, problems, nextSunday } from '../wwwroot/plan-model.js';

const song = (id, title, themeId = '00000000-0000-0000-0000-000000000001') => ({ meta: { id }, title, themeId });

test('nextSunday: a Sunday stays, other days move forward', () => {
  assert.equal(nextSunday(new Date(2026, 11, 6)), '2026-12-06');   // Sunday
  assert.equal(nextSunday(new Date(2026, 11, 7)), '2026-12-13');   // Monday
  assert.equal(nextSunday(new Date(2026, 11, 12)), '2026-12-13');  // Saturday
});

test('a new plan is version 0 with no slots', () => {
  const p = newPlan('Service', '2026-12-13');
  assert.equal(p.meta.version, 0);
  assert.match(p.meta.id, /^[0-9a-f-]{36}$/);
  assert.deepEqual(p.slots, []);
});

test('add, move and remove keep order numbers contiguous', () => {
  const p = newPlan();
  const a = addSlot(p, 'Heading'), b = addSlot(p, 'Song'), c = addSlot(p, 'Talk');
  assert.deepEqual(p.slots.map(s => s.order), [0, 1, 2]);
  assert.ok(moveSlot(p, c.id, -1));
  assert.deepEqual(orderedSlots(p).map(s => s.id), [a.id, c.id, b.id]);
  assert.deepEqual(p.slots.map(s => s.order), [0, 1, 2]);
  assert.equal(moveSlot(p, a.id, -1), false);   // already first
  assert.equal(moveSlot(p, b.id, 1), false);    // already last
  removeSlot(p, c.id);
  assert.deepEqual(p.slots.map(s => [s.id, s.order]), [[a.id, 0], [b.id, 1]]);
});

test('slots from the server are read in stored order, not array order', () => {
  const p = newPlan();
  p.slots = [{ id: 'b', order: 1 }, { id: 'a', order: 0 }];
  assert.deepEqual(orderedSlots(p).map(s => s.id), ['a', 'b']);
});

test('choosing a song fills the title if empty, keeps a typed one, and makes the slot Ready', () => {
  const p = newPlan();
  const s = addSlot(p, 'Song');
  setSlotSong(s, song('11111111-1111-1111-1111-111111111111', 'Amazing Grace'));
  assert.equal(s.title, 'Amazing Grace'); assert.equal(s.status, 'Ready');
  assert.equal(s.songId, '11111111-1111-1111-1111-111111111111');
  s.title = 'Opening hymn';
  setSlotSong(s, song('22222222-2222-2222-2222-222222222222', 'How Great'));
  assert.equal(s.title, 'Opening hymn');
});

test('clearing the song empties the slot', () => {
  const s = addSlot(newPlan(), 'Song');
  setSlotSong(s, song('11111111-1111-1111-1111-111111111111', 'X'));
  assert.equal(s.status, 'Ready');
  setSlotSong(s, null);
  assert.equal(s.status, 'Empty'); assert.equal(s.songId, undefined);
});

test('status follows content: typed text is Ready, blank is Empty, an old Draft becomes Ready', () => {
  const s = addSlot(newPlan(), 'Scripture');
  s.content = 'John 3:16';
  assert.equal(syncStatus(s).status, 'Ready');
  s.content = '  '; assert.equal(syncStatus(s).status, 'Empty');
  s.content = 'x'; s.status = 'Draft'; assert.equal(syncStatus(s).status, 'Ready');
});

test('summary and problems describe what is left', () => {
  const p = newPlan();
  const a = addSlot(p, 'Song'), b = addSlot(p, 'Talk'), c = addSlot(p, 'Scripture');
  a.title = 'Opening'; setSlotSong(a, song('11111111-1111-1111-1111-111111111111', 'X')); 
  b.title = 'Sermon';
  assert.deepEqual(summarize(p), { total: 3, Empty: 2, Ready: 1, complete: false });
  const library = new Map([['11111111-1111-1111-1111-111111111111', {}]]);
  assert.deepEqual(problems(p, library), ['Sermon: nothing chosen yet.', 'Scripture slot 3: nothing chosen yet.']);
  assert.deepEqual(problems(p, new Map())[0], 'Opening: the song is no longer in the library.');
  b.content = 'Notes'; c.content = 'Ps 23';
  assert.ok(summarize(p).complete);
});

test('an empty plan is not complete', () => assert.equal(summarize(newPlan()).complete, false));
