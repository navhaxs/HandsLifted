// Pure helpers for portal media (the MediaRef contract in HandsLiftedApp.Portal/Records.cs and the item JSON of pb_hooks/portal_media.js).
// No DOM, no network: tested in test/media-model.test.mjs.

// Must match the allow-list in pb_hooks/portal_media.js (the server decides; this only saves a pointless upload).
export const EXTENSIONS = {
  image: ['png', 'jpg', 'jpeg', 'gif', 'webp', 'bmp'],
  video: ['mp4', 'm4v', 'webm', 'mov', 'mkv'],
  audio: ['mp3', 'wav', 'ogg', 'm4a'],
  font: ['ttf', 'otf', 'woff', 'woff2'],
};
export const ACCEPT = Object.values(EXTENSIONS).flat().map(e => '.' + e).join(',');

export const extensionOf = name => { const i = name.lastIndexOf('.'); return i >= 0 ? name.slice(i + 1).toLowerCase() : ''; };

/** 'image' | 'video' | 'audio' | 'font' | null, by file name. */
export const kindOfName = name => Object.entries(EXTENSIONS).find(([, list]) => list.includes(extensionOf(name)))?.[0] ?? null;

/** The same for a server item (it carries the mime type the server decided). */
export const kindOfItem = item => (item.mime ?? '').split('/')[0] === 'image' ? 'image'
  : item.mime?.startsWith('video/') ? 'video' : item.mime?.startsWith('audio/') ? 'audio' : item.mime?.startsWith('font/') ? 'font' : null;

export function formatSize(bytes) {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1048576) return `${(bytes / 1024).toFixed(0)} KB`;
  if (bytes < 1073741824) return `${(bytes / 1048576).toFixed(1)} MB`;
  return `${(bytes / 1073741824).toFixed(2)} GB`;
}

/** Why a file cannot be uploaded, or null when it can. */
export function problemWith(file) {
  if (!kindOfName(file.name)) return `${file.name}: .${extensionOf(file.name) || '?'} files are not accepted.`;
  if (file.size < 1) return `${file.name}: the file is empty.`;
  return null;
}

/** The reference a theme/slot stores for a server media item (kind Server; see MediaRef). */
export const refOf = item => ({ kind: 'Server', name: item.name, md5: item.md5, serverFileId: item.id });

/** Tidies a path typed under the Google Drive folder: forward slashes, no leading/trailing slash. Returns null for an empty path
 *  or one that climbs out of the folder ("..") or is a drive path / URL (the desktop would refuse it anyway). */
export function cleanDrivePath(text) {
  const parts = String(text ?? '').trim().replace(/\\/g, '/').split('/').map(p => p.trim()).filter(p => p && p !== '.');
  if (!parts.length || parts.some(p => p === '..' || p.includes(':'))) return null;
  return parts.join('/');
}

/** A Drive reference: the file is found by its path under the Google Drive folder on each desktop (kind Drive). */
export const driveRefOf = path => {
  const clean = cleanDrivePath(path);
  return clean ? { kind: 'Drive', name: clean.split('/').pop(), driveRelativePath: clean } : null;
};

/** The Drive path of a reference, or '' when it is not a Drive reference. */
export const drivePathOf = ref => (ref?.kind === 'Drive' && ref.driveRelativePath) ? ref.driveRelativePath : '';

/** The media id a reference points at on this server, or null (Drive/Local references are not loaded by the page). */
export const serverIdOf = ref => (ref?.kind === 'Server' && ref.serverFileId) ? ref.serverFileId : null;

/** The asset path the web core renders a reference from (WebAssets.PathOf in the WASM core). */
export const assetPathOf = ref => { const id = serverIdOf(ref); return id ? 'media://' + id : null; };

/** Images first by name, for the background picker. Deleted items are left out. */
/** Pictures and videos (what an announcement slide can show), by name. Deleted items are left out. */
export const pickableVisuals = items => [...items].filter(i => !i.deleted && ['image', 'video'].includes(kindOfItem(i))).sort((a, b) => a.name.localeCompare(b.name));

/** Select value for a reference this page cannot offer (a Drive or Local file set elsewhere): picking it again changes nothing. */
export const KEEP_MEDIA = '__keep__';

/**
 * The choices for a slot's "picture or video" select: none, the library's pictures and videos, plus the slot's current file when it
 * is not among them (deleted, or a Drive/Local reference set on the desktop) so that saving the plan does not silently change it.
 * Returns [{ value, label }]; the value is a media id, '' for none, or KEEP_MEDIA.
 */
export function visualOptions(items, current) {
  const list = pickableVisuals(items).map(i => ({ value: i.id, label: i.name }));
  const out = [{ value: '', label: '(none)' }, ...list];
  const id = serverIdOf(current);
  if (current && !id) out.push({ value: KEEP_MEDIA, label: `${current.name} (set elsewhere)` });
  else if (id && !list.some(o => o.value === id)) out.push({ value: id, label: `${current.name} (not in the library)` });
  return out;
}

export const pickableImages =items => [...items].filter(i => !i.deleted && kindOfItem(i) === 'image').sort((a, b) => a.name.localeCompare(b.name));
