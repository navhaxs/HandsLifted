// The "Service plan" panel: pick or create a plan, edit its slots (song slots point at library songs), save it to the server.
// Any signed-in role may edit plans; only admins/editors change the song library (see portal_lib.js).
import { refOf, serverIdOf, pickableVisuals } from './media-model.js';
import { SLOT_TYPES, newPlan, addSlot, removeSlot, moveSlot, orderedSlots, setSlotSong, syncStatus, summarize, problems, planLabel,
  isMediaGroup, normalizeMedia, clearMediaGroup, addMediaItem, removeMediaItem, moveMediaItem, setMediaCaption, setLoop, setAutoAdvance } from './plan-model.js';

const $ = id => document.getElementById(id);
const el = (tag, props = {}, ...children) => { const e = Object.assign(document.createElement(tag), props); e.append(...children); return e; };

export function initPlans(lib, media) {
  const { client, songs } = lib;
  const mediaItems = () => media?.items ?? new Map(); // the media library (id -> item), for the media-group picker
  const plans = new Map();   // uuid -> {record, version}
  let current = null;        // {record, version}: the plan being edited (a working copy)
  let dirty = false;

  const say = (text, bad = false) => { $('planMsg').textContent = text; $('planMsg').className = bad ? 'bad' : 'muted'; };
  const guard = fn => async (...a) => { try { await fn(...a); } catch (e) { say(e.message === 'Failed to fetch' ? 'Server not reachable.' : e.message, true); } };
  const touch = () => { dirty = true; renderSummary(); };

  function renderPicker() {
    const select = $('planList');
    const keep = current?.record.meta.id ?? select.value;
    select.replaceChildren(...[...plans.values()].sort((a, b) => b.record.date.localeCompare(a.record.date)).map(p => new Option(planLabel(p.record), p.record.meta.id)));
    if (plans.has(keep)) select.value = keep;
  }

  function renderSummary() {
    if (!current) { $('planSummary').textContent = ''; return; }
    const s = summarize(current.record);
    $('planSummary').textContent = `${s.total} slots: ${s.Ready} filled, ${s.Empty} empty` + (dirty ? ' - unsaved changes' : '');
    const list = problems(current.record, songs);
    $('planProblems').replaceChildren(...list.map(t => el('li', { textContent: t })));
    $('planProblems').hidden = !list.length;
  }

  function songOptions(slot) {
    const options = [new Option('(no song)', '')];
    const sorted = [...songs.entries()].sort((a, b) => a[1].record.title.localeCompare(b[1].record.title));
    for (const [id, v] of sorted) options.push(new Option(v.record.title || '(untitled)', id));
    // a song deleted from the library stays visible so the plan does not silently change
    if (slot.songId && !songs.has(slot.songId)) options.push(new Option('(missing song)', slot.songId));
    return options;
  }

  function renderSlot(slot, index, count) {
    const type = el('select', { title: 'Type' }, ...SLOT_TYPES.map(t => new Option(t, t)));
    type.value = slot.type;
    type.onchange = () => {
      slot.type = type.value;
      if (slot.type !== 'Song') { delete slot.songId; delete slot.themeId; }
      if (!isMediaGroup(slot)) clearMediaGroup(slot); // hidden files would still count as content
      syncStatus(slot); touch(); renderSlots();
    };

    const title = el('input', { value: slot.title, placeholder: 'Title', title: 'Title' });
    title.oninput = () => { slot.title = title.value; touch(); };
    const owner = el('input', { value: slot.owner ?? '', placeholder: 'Who', title: 'Owner' });
    owner.oninput = () => { owner.value ? slot.owner = owner.value : delete slot.owner; touch(); };

    const group = isMediaGroup(slot);
    if (group) title.placeholder = slot.type === 'Announcement' ? 'Group title, e.g. Church announcements' : 'Group title';

    let what;
    if (group) {
      // notes for the team: never shown on the slides, the pictures and videos below are
      what = el('input', { value: slot.content ?? '', title: 'Notes', placeholder: 'Notes for the team (not shown on the slides)' });
      what.oninput = () => { slot.content = what.value; touch(); };
    } else if (slot.type === 'Song') {
      what = el('select', { title: 'Song' }, ...songOptions(slot));
      what.value = slot.songId ?? '';
      what.onchange = () => { setSlotSong(slot, songs.get(what.value)?.record ?? null); touch(); renderSlots(); };
    } else {
      what = el('input', { value: slot.content ?? '', title: 'Content', placeholder: slot.type === 'Scripture' ? 'e.g. John 3:16-21' : 'Notes or text' });
      what.oninput = () => { slot.content = what.value; syncStatus(slot); touch(); };
    }


    const button = (text, label, onclick, disabled = false) => el('button', { type: 'button', textContent: text, title: label, disabled, onclick });
    const open = slot.type === 'Song' && slot.songId && songs.has(slot.songId)
      ? button('Open', 'Open this song in the Songs tab', () => { if (lib.openSong(slot.songId)) location.hash = '#songs'; }) : '';

    // a group of pictures and videos (a MediaGroupItem on the desktop): one row per entry, then an "add" picker and the group options
    let visual = '';
    if (group) {
      normalizeMedia(slot);
      const rows = (slot.mediaItems ?? []).map((entry, i, all) => {
        const id = serverIdOf(entry.media);
        const note = !id ? ' (set elsewhere)' : mediaItems().get(id) ? '' : ' (not in the library)';
        const caption = el('input', { value: entry.caption ?? '', placeholder: 'Caption (optional)', title: 'Caption' });
        caption.oninput = () => { setMediaCaption(entry, caption.value); touch(); };
        return el('li', { className: 'slotline' }, el('span', { className: 'entryName', textContent: entry.media.name + note }), caption,
          button('↑', 'Move up', () => { moveMediaItem(slot, entry.id, -1); touch(); renderSlots(); }, i === 0),
          button('↓', 'Move down', () => { moveMediaItem(slot, entry.id, 1); touch(); renderSlots(); }, i === all.length - 1),
          button('×', 'Remove this picture or video', () => { removeMediaItem(slot, entry.id); syncStatus(slot); touch(); renderSlots(); }));
      });
      const add = el('select', { title: 'Add a picture or video' }, new Option('Add a picture or video…', ''),
        ...pickableVisuals(mediaItems().values()).map(i => new Option(i.name, i.id)));
      add.onchange = () => {
        const item = mediaItems().get(add.value);
        if (!item) return;
        addMediaItem(slot, refOf(item)); syncStatus(slot); touch(); renderSlots();
      };
      const loop = el('input', { type: 'checkbox', checked: !!slot.loop, title: 'Start again after the last one' });
      loop.onchange = () => { setLoop(slot, loop.checked); touch(); };
      const seconds = el('input', { type: 'number', min: 0, step: 0.5, value: slot.autoAdvanceSeconds ?? '', placeholder: 'off', title: 'Seconds per slide (blank = move on by hand)' });
      seconds.oninput = () => { setAutoAdvance(slot, seconds.value); touch(); };
      visual = el('div', { className: 'mediaGroup' },
        rows.length ? el('ol', { className: 'entries' }, ...rows) : el('p', { className: 'hint', textContent: 'No pictures or videos yet.' }),
        el('div', { className: 'slotline' }, add,
          el('label', { className: 'inline' }, loop, ' Loop'),
          el('label', { className: 'inline' }, 'Seconds per slide ', seconds)));
    }

    return el('li', { className: 'slot' },
      el('div', { className: 'slotline' }, type, title, owner),
      el('div', { className: 'slotline' }, what, open,
        button('↑', 'Move up', () => { moveSlot(current.record, slot.id, -1); touch(); renderSlots(); }, index === 0),
        button('↓', 'Move down', () => { moveSlot(current.record, slot.id, 1); touch(); renderSlots(); }, index === count - 1),
        button('×', 'Remove this slot', () => { removeSlot(current.record, slot.id); touch(); renderSlots(); })),
      visual);
  }

  function renderSlots() {
    const list = current ? orderedSlots(current.record) : [];
    $('slotList').replaceChildren(...list.map((s, i) => renderSlot(s, i, list.length)));
    renderSummary();
  }

  function show() {
    const signedIn = !!client.user;
    $('plansPanel').hidden = !signedIn;
    if (!signedIn) { plans.clear(); current = null; return; }
    $('planEditor').hidden = !current;
    renderPicker();
    if (current) { $('planName').value = current.record.name; $('planDate').value = current.record.date; }
    renderSlots();
  }

  function open(entry) {
    current = { record: structuredClone(entry.record), version: entry.version };
    current.record.slots.forEach(syncStatus); // statuses follow content (older plans may say Draft)
    dirty = false;
    show();
  }

  async function refresh() {
    const r = await client.pull(['plans']);
    plans.clear();
    for (const e of r.records.filter(e => !e.meta.deleted)) plans.set(e.meta.id, { record: e.data, version: e.meta.version });
    // keep the working copy if it has unsaved edits; otherwise follow the server's copy
    if (current && plans.has(current.record.meta.id) && !dirty) open(plans.get(current.record.meta.id));
    else show();
    say(`${plans.size} plans on the server.`);
    return `${plans.size} plan${plans.size === 1 ? '' : 's'}`;
  }

  async function save() {
    const record = current.record;
    let result = await client.push('plans', record, current.version);
    if (result.outcome === 'Rejected' && result.serverCopy) {
      const theirs = result.serverCopy.meta.version;
      if (!confirm(`"${record.name}" was changed on the server since you opened it (version ${theirs}).\n\nOverwrite their version with yours?`)) return say('Not saved: someone else changed this plan. Reopen it to see their version.', true);
      result = await client.push('plans', record, theirs);
    }
    if (result.outcome !== 'Accepted') return say(result.message ?? 'Rejected.', true);
    plans.set(record.meta.id, { record: structuredClone(record), version: result.newVersion });
    current.version = result.newVersion;
    dirty = false;
    show();
    say(`Saved "${record.name}" (version ${result.newVersion}).`);
  }

  $('planName').addEventListener('input', () => { current.record.name = $('planName').value; touch(); });
  $('planDate').addEventListener('input', () => { if ($('planDate').value) { current.record.date = $('planDate').value; touch(); } });
  $('openPlan').addEventListener('click', () => { const e = plans.get($('planList').value); if (e) open(e); });
  $('newPlan').addEventListener('click', () => { current = { record: newPlan(), version: 0 }; dirty = true; show(); say('New plan: add slots, then save.'); });
  $('savePlan').addEventListener('click', guard(save));
  $('refreshPlans').addEventListener('click', guard(refresh));
  $('addSlot').addEventListener('click', () => {
    addSlot(current.record, $('addSlotType').value);
    touch(); renderSlots();
    // show where it went: scroll the new (last) slot into view and put the cursor in its title
    const added = $('slotList').lastElementChild;
    added?.scrollIntoView({ block: 'nearest' });
    added?.querySelector('input')?.focus();
    added?.classList.add('just-added');
  });
  for (const t of SLOT_TYPES) $('addSlotType').add(new Option(t, t));

  // follow sign-in/out and library refreshes (the song names in the pickers); the data itself is loaded by the gate (gate.js)
  lib.onChange(show);
  show();
  return { refresh, refreshSlots: () => { if (current) renderSlots(); } };
}
