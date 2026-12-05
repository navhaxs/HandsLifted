// Pure logic for service plans (the PlanRecord / SlotRecord contract in HandsLiftedApp.Portal/Records.cs). No DOM, no network.
// Enums travel as strings, property names are camelCase, `date` is 'yyyy-MM-dd'.
export const SLOT_TYPES = ['Song', 'Talk', 'Announcement', 'Media', 'Scripture', 'Heading'];
export const SLOT_STATUSES = ['Empty', 'Draft', 'Ready'];

const newId = () => crypto.randomUUID();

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

/** A slot is empty when it carries nothing a service could use. */
export const hasContent = slot => !!(slot.songId || (slot.content ?? '').trim() || slot.media);

/**
 * Keeps Empty/Draft in step with what the slot holds. Ready is a person's decision and is only dropped when the slot is
 * emptied, since a Ready slot with nothing in it would pass the Saturday check wrongly.
 */
export function syncStatus(slot) {
  if (!hasContent(slot)) slot.status = 'Empty';
  else if (slot.status === 'Empty') slot.status = 'Draft';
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
  const counts = { Empty: 0, Draft: 0, Ready: 0 };
  for (const s of plan.slots) counts[s.status] = (counts[s.status] ?? 0) + 1;
  return { total: plan.slots.length, ...counts, complete: plan.slots.length > 0 && counts.Ready === plan.slots.length };
}

/** What still blocks the plan being ready: one message per slot that is not Ready. */
export function problems(plan, songs) {
  const out = [];
  for (const s of orderedSlots(plan)) {
    const name = s.title || `${s.type} slot ${s.order + 1}`;
    if (s.type === 'Song' && s.songId && songs && !songs.has(s.songId)) out.push(`${name}: the song is no longer in the library.`);
    else if (s.status === 'Empty') out.push(`${name}: nothing chosen yet.`);
    else if (s.status === 'Draft') out.push(`${name}: not marked ready.`);
  }
  return out;
}

/** Display text of a plan for pickers. */
export const planLabel = plan => `${plan.date} ${plan.name}`.trim();
