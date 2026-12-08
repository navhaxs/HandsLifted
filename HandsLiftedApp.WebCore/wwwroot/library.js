// The "Library" panel: sign in, list the server's songs and themes, load them into the editor, save the editor back.
// host = { getEditor() -> {title, copyright, lyrics, theme}, setSong({title, copyright, lyrics}), setTheme(themeRecord),
//          merge(kind, base, mine, theirs, choices) -> the .NET three-way merge (core.js) }
import { PortalClient } from './portal-client.js';
import { songFromEditor, editorFromSong } from './song-mapping.js';
import { pushWithMerge } from './merge-flow.js';
import { askParts } from './merge-dialog.js';

const $ = id => document.getElementById(id);

export async function initLibrary(host) {
  const client = new PortalClient();
  const songs = new Map();    // uuid -> {record, version}
  const themes = new Map();   // uuid -> {record, version}
  let current = null;         // the song loaded into the editor: {record, version}, or null for a new song
  const loadedThemes = new Map(); // uuid -> {record, version}: the theme as the editor got it (the merge base; the list may be newer)
  const listeners = [];       // called whenever the lists or the signed-in user change

  // the message shows in the signed-in strip, and on the sign-in screen (where the strip is not visible yet)
  const say = (text, bad = false) => {
    for (const id of ['libraryMsg', 'gateMsg']) { $(id).textContent = text; $(id).className = bad ? 'bad' : 'muted'; }
  };
  const guard = fn => async (...a) => { try { await fn(...a); } catch (e) { say(e.message === 'Failed to fetch' ? 'Server not reachable.' : e.message, true); } };

  function fill(select, map, label) {
    const keep = select.value;
    select.replaceChildren(...[...map.entries()]
      .sort((a, b) => label(a[1].record).localeCompare(label(b[1].record)))
      .map(([id, v]) => new Option(label(v.record) + (v.record.meta.deleted ? ' (deleted)' : ''), id)));
    if (map.has(keep)) select.value = keep;
  }

  function show() {
    const user = client.user;
    $('loginForm').hidden = !!user;
    $('libraryPanel').hidden = !user;
    $('songLibrary').hidden = !user;
    $('themeLibrary').hidden = !user;
    document.body.classList.toggle('signedin', !!user);
    if (!user) { for (const fn of listeners) fn(); return; }
    $('who').textContent = `${user.email} (${user.role})`;
    for (const id of ['saveSong', 'saveTheme']) $(id).disabled = !client.canEditLibrary;
    fill($('songList'), songs, r => r.title || '(untitled)');
    fill($('themeList'), themes, r => r.name || '(unnamed)');
    for (const fn of listeners) fn();
  }

  async function refresh() {
    const r = await client.pull(['songs', 'themes']);
    songs.clear(); themes.clear();
    for (const e of r.records.filter(e => !e.meta.deleted)) (e.collection === 'songs' ? songs : themes).set(e.meta.id, { record: e.data, version: e.meta.version });
    show();
    const summary = `${songs.size} songs, ${themes.size} themes`;
    say(`${summary} on the server.`);
    return summary;
  }

  /**
   * Push with the concurrency rules. When someone saved a newer version meanwhile, merge theirs with ours part by part (the copy the
   * editor loaded is the common base) and only ask about parts both sides changed; see merge-flow.js. Resolves
   * {version, record, merged, notes} or null (and says why). With no base to merge against the old rule applies: ask before overwriting.
   */
  async function save(collection, kind, record, version, base, what) {
    const flow = { push: (c, r, v) => client.push(c, r, v), merge: (...a) => host.merge(...a), ask: conflicts => askParts(what, conflicts) };
    let r = await pushWithMerge(flow, collection, kind, record, version, base);
    if (r.noBase) {
      const theirs = r.serverCopy.meta.version;
      if (!confirm(`${what} was changed on the server since you loaded it (version ${theirs}).\n\nOverwrite their version with yours?`)) { say('Not saved: someone else changed it. Reload it to see their version.', true); return null; }
      r = await pushWithMerge(flow, collection, kind, record, theirs, null);
    }
    if (r.cancelled) { say('Not saved. Reload it to see the other version.', true); return null; }
    if (!r.ok) { say(r.message ?? 'Rejected.', true); return null; }
    return r;
  }

  const mergedNote = r => r.merged && r.notes.length ? ' ' + r.notes.join('; ') + '.' : '';

  $('loginForm').addEventListener('submit', guard(async e => {
    e.preventDefault();
    say('Signing in...');
    await client.signIn($('email').value, $('password').value);
    $('password').value = '';
    say('');
    show(); // the page's gate sees the signed-in user and loads the data (see gate.js)
  }));
  $('signOut').addEventListener('click', () => { client.signOut(); songs.clear(); themes.clear(); current = null; show(); say(''); });
  for (const b of document.querySelectorAll('.refreshLibrary')) b.addEventListener('click', guard(refresh));

  $('loadSong').addEventListener('click', () => {
    const entry = songs.get($('songList').value);
    if (!entry) return;
    current = entry;
    host.setSong(editorFromSong(entry.record));
    const theme = themes.get(entry.record.themeId);
    if (theme) { loadedThemes.set(theme.record.meta.id, theme); host.setTheme(structuredClone(theme.record)); }
    say(`Loaded "${entry.record.title}" (version ${entry.version}).`);
  });
  $('newSong').addEventListener('click', () => { current = null; host.setSong({ title: '', copyright: '', lyrics: '' }); say('New song.'); });

  $('saveSong').addEventListener('click', guard(async () => {
    const editor = host.getEditor();
    if (!editor.title.trim()) return say('Give the song a title first.', true);
    const record = songFromEditor(editor, current?.record ?? null, themes.has(editor.theme.meta.id) ? editor.theme.meta.id : null);
    const r = await save('songs', 'song', record, current?.version ?? 0, current?.record ?? null, `"${editor.title}"`);
    if (!r) return;
    current = { record: { ...r.record, meta: { ...r.record.meta, version: r.version } }, version: r.version };
    if (r.merged) host.setSong(editorFromSong(r.record)); // show what the server holds now: it has the other person's changes too
    await refresh();
    $('songList').value = r.record.meta.id;
    say(`${r.merged ? 'Merged and saved' : 'Saved'} "${r.record.title}" (version ${r.version}).${mergedNote(r)}`);
  }));

  $('loadTheme').addEventListener('click', () => {
    const entry = themes.get($('themeList').value);
    if (!entry) return;
    loadedThemes.set(entry.record.meta.id, entry);
    host.setTheme(structuredClone(entry.record));
    say(`Loaded theme "${entry.record.name}" (version ${entry.version}).`);
  });

  $('saveTheme').addEventListener('click', guard(async () => {
    const { theme } = host.getEditor();
    const record = structuredClone(theme);
    const base = loadedThemes.get(record.meta.id) ?? null;
    const r = await save('themes', 'theme', record, base?.version ?? 0, base?.record ?? null, `Theme "${record.name}"`);
    if (!r) return;
    loadedThemes.set(r.record.meta.id, { record: { ...r.record, meta: { ...r.record.meta, version: r.version } }, version: r.version });
    if (r.merged) host.setTheme(structuredClone(r.record));
    await refresh();
    $('themeList').value = r.record.meta.id;
    say(`${r.merged ? 'Merged and saved' : 'Saved'} theme "${r.record.name}" (version ${r.version}).${mergedNote(r)}`);
  }));

  /** Loads a library song (and its theme) into the editor; false when it is not in the library. */
  function openSong(id) {
    const entry = songs.get(id);
    if (!entry) return false;
    $('songList').value = id;
    $('loadSong').click();
    return true;
  }

  try { await client.restore(); } catch (e) { say(e.message === 'Failed to fetch' ? 'Server not reachable.' : e.message, true); }
  show();
  return { client, songs, themes, openSong, refresh, onChange: fn => listeners.push(fn) };
}
