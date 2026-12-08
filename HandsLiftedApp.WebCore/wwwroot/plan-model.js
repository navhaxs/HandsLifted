// Pure logic for service plans (the PlanRecord / SlotRecord contract in HandsLiftedApp.Portal/Records.cs). No DOM, no network.
// Enums travel as strings, property names are camelCase, `date` is 'yyyy-MM-dd'.
export const SLOT_TYPES = ['Song', 'Talk', 'Media', 'Scripture', 'Heading'];

import { uuid } from './uuid.js';
const newId = () => uuid();

/** The next Sunday on or after `from` (local time), as 'yyyy-MM-dd'. */
export function nextSunday(from = new Date()) {
  const d = new Date(from.getFullYear(), from.getMonth(), from.getDate());
  d.setDate(d.getDate() + ((7 - d.getDay()) % 7));
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

export function newPlan(name = 'Sunday service', date = nextSunday()) {
  return { meta: { id: newId(), version: 0, updatedAt: new Date().toISOString(), deleted: false }, date, name, slots: [], schemaVersion: 1 };
}

export function newSlot(type = 'Song') {
  return { id: newId(), type, order: 0, title: '', status: 'Empty' };
}

const renumber = plan => { plan.slots.forEach((s, i) => { s.order = i; }); return plan; };

/** Slots in service order (the stored order field wins, list position breaks ties). */
export const orderedSlots = plan => plan.slots.map((s, i) => [s, i]).sort((a, b) => a[0].order - b[0].order || a[1] - b[1]).map(x => x[0]);

export function addSlot(plan, type) {
  const slot = newSlot(type);
  plan.slots = orderedSlots(plan);
  plan.slots.push(slot);
  renumber(plan);
  return slot;
}

export function removeSlot(plan, slotId) {
  plan.slots = orderedSlots(plan).filter(s => s.id !== slotId);
  renumber(plan);
}

/** Moves a slot up (-1) or down (+1); a move past either end does nothing. Returns whether it moved. */
export function moveSlot(plan, slotId, delta) {
  const list = orderedSlots(plan);
  const from = list.findIndex(s => s.id === slotId), to = from + delta;
  if (from < 0 || to < 0 || to >= list.length) return false;
  [list[from], list[to]] = [list[to], list[from]];
  plan.slots = list;
  renumber(plan);
  return true;
}

/** A Media slot is a group of pictures/videos (a desktop MediaGroupItem). Plans saved with the old 'Announcement' type are the same thing. */
export const isMediaGroup = slot => slot.type === 'Media' || slot.type === 'Announcement';

/** Rewrites the retired 'Announcement' type to 'Media' (and an older single `media` into `mediaItems`). */
export function upgradeSlot(slot) {
  if (slot.type === 'Announcement') slot.type = 'Media';
  return isMediaGroup(slot) ? normalizeMedia(slot) : slot;
}

/** The group's entries: `mediaItems`, or a single entry for an older plan that kept one `media` reference. */
export const entriesOf = slot => slot.mediaItems?.length ? slot.mediaItems : slot.media ? [{ id: slot.id, media: slot.media }] : [];

/** Moves an older single `media` reference into `mediaItems` so the editor works on one shape. */
export function normalizeMedia(slot) {
  if (slot.media) {
    if (!slot.mediaItems?.length) slot.mediaItems = [{ id: newId(), media: slot.media }];
    delete slot.media;
  }
  return slot;
}

/** Drops everything that only a media group uses (a hidden file would still count as content). */
export function clearMediaGroup(slot) {
  delete slot.media; delete slot.mediaItems; delete slot.loop; delete slot.autoAdvanceSeconds;
  return slot;
}

/** Appends a picture/video (a MediaRef) to the group. Returns the new entry. */
export function addMediaItem(slot, ref) {
  normalizeMedia(slot);
  const entry = { id: newId(), media: ref };
  (slot.mediaItems ??= []).push(entry);
  return entry;
}

export function removeMediaItem(slot, entryId) {
  normalizeMedia(slot);
  slot.mediaItems = (slot.mediaItems ?? []).filter(e => e.id !== entryId);
  if (!slot.mediaItems.length) delete slot.mediaItems;
}

/** Moves an entry up (-1) or down (+1); returns whether it moved. */
export function moveMediaItem(slot, entryId, delta) {
  normalizeMedia(slot);
  const list = slot.mediaItems ?? [];
  const from = list.findIndex(e => e.id === entryId), to = from + delta;
  if (from < 0 || to < 0 || to >= list.length) return false;
  [list[from], list[to]] = [list[to], list[from]];
  return true;
}

/** Sets or clears (blank) an entry's caption. */
export function setMediaCaption(entry, text) {
  text?.trim() ? entry.caption = text : delete entry.caption;
}

/** Turns looping on/off; off removes the field (the desktop default). */
export function setLoop(slot, on) { on ? slot.loop = true : delete slot.loop; }

/** Seconds per picture before moving on by itself; blank, zero or junk removes the timer. */
export function setAutoAdvance(slot, text) {
  const n = Number(String(text ?? '').trim());
  Number.isFinite(n) && n > 0 ? slot.autoAdvanceSeconds = n : delete slot.autoAdvanceSeconds;
}

/** A slot is empty when it carries nothing a service could use. (Notes in `content` do not fill a media group: they are never shown.) */
export const hasContent = slot => isMediaGroup(slot)
  ? entriesOf(slot).length > 0
  : !!(slot.songId || (slot.content ?? '').trim());

/**
 * A slot is Ready as soon as it holds something, Empty otherwise: the status follows the content and nobody sets it by hand.
 * (An older plan may carry 'Draft'; it becomes Ready here. The contract enum keeps Draft so such plans still load.)
 */
export function syncStatus(slot) {
  slot.status = hasContent(slot) ? 'Ready' : 'Empty';
  return slot;
}

/** Points a song slot at a library song (null clears it). An empty slot title takes the song's title; a typed one is kept. */
export function setSlotSong(slot, song) {
  if (!song) {
    delete slot.songId; delete slot.themeId;
  } else {
    slot.songId = song.meta.id;
    slot.themeId = song.themeId;
    if (!slot.title) slot.title = song.title;
  }
  return syncStatus(slot);
}

export function summarize(plan) {
  const counts = { Empty: 0, Ready: 0 };
  for (const s of plan.slots) counts[hasContent(s) ? 'Ready' : 'Empty']++;
  return { total: plan.slots.length, ...counts, complete: plan.slots.length > 0 && counts.Ready === plan.slots.length };
}

/** What still blocks the plan being ready: one message per slot that is still empty. */
export function problems(plan, songs) {
  const out = [];
  for (const s of orderedSlots(plan)) {
    const name = s.title || `${s.type} slot ${s.order + 1}`;
    if (s.type === 'Song' && s.songId && songs && !songs.has(s.songId)) out.push(`${name}: the song is no longer in the library.`);
    else if (!hasContent(s)) out.push(`${name}: nothing chosen yet.`);
  }
  return out;
}

/** Display text of a plan for pickers. */
export const planLabel = plan => `${plan.date} ${plan.name}`.trim();
