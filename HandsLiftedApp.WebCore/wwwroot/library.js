// The "Library" panel: sign in, list the server's songs and themes, load them into the editor, save the editor back.
// host = { getEditor() -> {title, copyright, lyrics, theme}, setSong({title, copyright, lyrics}), setTheme(themeRecord) }
import { PortalClient } from './portal-client.js';
import { songFromEditor, editorFromSong } from './song-mapping.js';

const $ = id => document.getElementById(id);

export async function initLibrary(host) {
  const client = new PortalClient();
  const songs = new Map();    // uuid -> {record, version}
  const themes = new Map();   // uuid -> {record, version}
  let current = null;         // the song loaded into the editor: {record, version}, or null for a new song
  const listeners = [];       // called whenever the lists or the signed-in user change

  const say = (text, bad = false) => { $('libraryMsg').textContent = text; $('libraryMsg').className = bad ? 'bad' : 'muted'; };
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
    say(`${songs.size} songs, ${themes.size} themes on the server.`);
  }

  /** Push with the concurrency rules: on a conflict ask before overwriting someone else's newer version. */
  async function save(collection, record, version, what) {
    let result = await client.push(collection, record, version);
    if (result.outcome === 'Rejected' && result.serverCopy) {
      const theirs = result.serverCopy.meta.version;
      if (!confirm(`${what} was changed on the server since you loaded it (version ${theirs}).\n\nOverwrite their version with yours?`)) { say('Not saved: someone else changed it. Reload it to see their version.', true); return null; }
      result = await client.push(collection, record, theirs);
    }
    if (result.outcome !== 'Accepted') { say(result.message ?? 'Rejected.', true); return null; }
    return result.newVersion;
  }

  $('loginForm').addEventListener('submit', guard(async e => {
    e.preventDefault();
    say('Signing in...');
    await client.signIn($('email').value, $('password').value);
    $('password').value = '';
    await refresh();
  }));
  $('signOut').addEventListener('click', () => { client.signOut(); songs.clear(); themes.clear(); current = null; show(); say(''); });
  $('refreshLibrary').addEventListener('click', guard(refresh));

  $('loadSong').addEventListener('click', () => {
    const entry = songs.get($('songList').value);
    if (!entry) return;
    current = entry;
    host.setSong(editorFromSong(entry.record));
    const theme = themes.get(entry.record.themeId);
    if (theme) host.setTheme(structuredClone(theme.record));
    say(`Loaded "${entry.record.title}" (version ${entry.version}).`);
  });
  $('newSong').addEventListener('click', () => { current = null; host.setSong({ title: '', copyright: '', lyrics: '' }); say('New song.'); });

  $('saveSong').addEventListener('click', guard(async () => {
    const editor = host.getEditor();
    if (!editor.title.trim()) return say('Give the song a title first.', true);
    const record = songFromEditor(editor, current?.record ?? null, themes.has(editor.theme.meta.id) ? editor.theme.meta.id : null);
    const version = await save('songs', record, current?.version ?? 0, `"${editor.title}"`);
    if (version === null) return;
    current = { record: { ...record, meta: { ...record.meta, version } }, version };
    await refresh();
    $('songList').value = record.meta.id;
    say(`Saved "${editor.title}" (version ${version}).`);
  }));

  $('loadTheme').addEventListener('click', () => {
    const entry = themes.get($('themeList').value);
    if (!entry) return;
    host.setTheme(structuredClone(entry.record));
    say(`Loaded theme "${entry.record.name}" (version ${entry.version}).`);
  });

  $('saveTheme').addEventListener('click', guard(async () => {
    const { theme } = host.getEditor();
    const record = structuredClone(theme);
    const version = await save('themes', record, themes.get(record.meta.id)?.version ?? 0, `Theme "${record.name}"`);
    if (version === null) return;
    await refresh();
    $('themeList').value = record.meta.id;
    say(`Saved theme "${record.name}" (version ${version}).`);
  }));

  /** Loads a library song (and its theme) into the editor; false when it is not in the library. */
  function openSong(id) {
    const entry = songs.get(id);
    if (!entry) return false;
    $('songList').value = id;
    $('loadSong').click();
    return true;
  }

  if (await client.restore()) await guard(refresh)(); else show();
  return { client, songs, themes, openSong, onChange: fn => listeners.push(fn) };
}
