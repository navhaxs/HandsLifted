// The "Media" panel: upload pictures/fonts/audio/video to the portal, browse what is there, delete. Files live in PocketBase
// (MediaRef kind Server). Any signed-in role can see them; only admins/editors upload or delete (the server decides).
//
// Returns a handle: { items (Map id -> item), bytesOf(id, md5) -> ArrayBuffer verified against the checksum, onChange(fn) }.
import { md5OfBlob, md5OfBytes } from './md5.js';
import { uuid } from './uuid.js';
import { ACCEPT, kindOfItem, formatSize, problemWith } from './media-model.js';

const $ = id => document.getElementById(id);
const el = (tag, props = {}, ...children) => { const e = Object.assign(document.createElement(tag), props); e.append(...children); return e; };

export function initMedia(lib) {
  const { client } = lib;
  const items = new Map();        // id -> item (deleted ones too, so a theme can still say what is missing)
  const bytes = new Map();        // id -> ArrayBuffer, kept so a thumbnail and the renderer share one download
  const thumbs = new Map();       // id -> object URL
  const listeners = [];

  const say = (text, bad = false) => { $('mediaMsg').textContent = text; $('mediaMsg').className = bad ? 'bad' : 'muted'; };
  const changed = () => { for (const fn of listeners) fn(); };

  async function bytesOf(id, md5) {
    if (!bytes.has(id)) {
      const data = await client.downloadMedia(id);
      const actual = md5OfBytes(new Uint8Array(data));
      if (md5 && actual !== md5) throw new Error('The downloaded file does not match its checksum: it may be damaged.');
      bytes.set(id, data);
    }
    return bytes.get(id);
  }

  async function thumbUrl(item) {
    if (!thumbs.has(item.id)) thumbs.set(item.id, URL.createObjectURL(new Blob([await bytesOf(item.id, item.md5)], { type: item.mime })));
    return thumbs.get(item.id);
  }

  function render() {
    const canEdit = client.canEditLibrary;
    $('mediaUpload').hidden = !canEdit;
    const live = [...items.values()].filter(i => !i.deleted).sort((a, b) => a.name.localeCompare(b.name));
    $('mediaList').replaceChildren(...live.map(item => {
      const thumb = el('div', { className: 'thumb' });
      if (kindOfItem(item) === 'image') thumbUrl(item).then(url => thumb.replaceChildren(el('img', { src: url, alt: item.name, loading: 'lazy' }))).catch(() => { thumb.textContent = '?'; });
      else thumb.textContent = (kindOfItem(item) ?? 'file').toUpperCase();
      const remove = el('button', { type: 'button', textContent: 'Delete', title: 'Remove this file from the library', hidden: !canEdit });
      remove.onclick = async () => {
        if (!confirm(`Delete "${item.name}"?\n\nThemes that use it will show their background colour instead.`)) return;
        try { await client.deleteMedia(item.id); await refresh(); say(`Deleted "${item.name}".`); } catch (e) { say(e.message, true); }
      };
      return el('li', { className: 'media' }, thumb, el('span', { className: 'mediaName', textContent: item.name, title: item.name }), el('small', { className: 'muted', textContent: formatSize(item.size) }), remove);
    }));
    say(live.length ? `${live.length} file${live.length === 1 ? '' : 's'} in the library.` : 'No files yet.');
  }

  async function refresh() {
    items.clear();
    for (const item of await client.listMedia()) items.set(item.id, item);
    render();
    changed();
    const n = [...items.values()].filter(i => !i.deleted).length;
    return `${n} file${n === 1 ? '' : 's'}`;
  }

  /** Uploads the files one at a time; a file already in the library (same checksum) is not sent again. */
  async function upload(files) {
    let added = 0, skipped = 0;
    for (const file of files) {
      const problem = problemWith(file);
      if (problem) { say(problem, true); continue; }
      try {
        say(`Reading ${file.name}...`);
        const md5 = await md5OfBlob(file, f => say(`Reading ${file.name}... ${Math.round(f * 100)}%`));
        const same = [...items.values()].find(i => !i.deleted && i.md5 === md5);
        if (same) { skipped++; say(`${file.name} is already in the library as "${same.name}".`); continue; }
        const item = await client.uploadMedia({ id: uuid(), name: file.name, md5, file }, f => say(`Uploading ${file.name}... ${Math.round(f * 100)}%`));
        items.set(item.id, item);
        added++;
      } catch (e) { say(`${file.name}: ${e.message}`, true); return refresh(); }
    }
    await refresh();
    say(`${added} uploaded` + (skipped ? `, ${skipped} already there` : '') + '.');
  }

  $('mediaFile').accept = ACCEPT;
  $('mediaFile').addEventListener('change', e => { const files = [...e.target.files]; e.target.value = ''; upload(files); });
  $('refreshMedia').addEventListener('click', () => refresh().catch(e => say(e.message, true)));

  let lastUser = null;
  lib.onChange(() => {
    const user = client.user?.email ?? null;
    $('mediaPanel').hidden = !user;
    if (user !== lastUser) {
      lastUser = user;
      if (!user) { items.clear(); bytes.clear(); for (const u of thumbs.values()) URL.revokeObjectURL(u); thumbs.clear(); render(); }
    }
  });
  if (client.user) { lastUser = client.user.email; $('mediaPanel').hidden = false; } // the data is loaded by the gate (gate.js)

  return { items, bytesOf, refresh, onChange: fn => listeners.push(fn) };
}
