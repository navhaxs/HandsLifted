// Page text <-> SongRecord (the Portal contract). Pure functions, tested in test/song-mapping.test.mjs.
//
// The page edits a song as an ordered list of stanzas (blocks separated by a blank line). A loaded record keeps what the page
// cannot edit: stanza names / colours / themes, other arrangements, transition and motion settings. When the stanzas are the same
// ones in the same order the arrangements stay exactly as loaded; when stanzas were added, removed or moved, "Standard" becomes all
// stanzas in order and other arrangements lose the stanzas that no longer exist.
import { uuid } from './uuid.js';

const EMPTY_GUID ='00000000-0000-0000-0000-000000000000';
const DEFAULT_COLOUR = '#ffd9ecff';

export const blocksOf = lyrics => lyrics.split(/\n\s*\n/).map(s => s.trim()).filter(Boolean);

/** Lyrics text for the editor: one block per stanza, in stanza order. */
export function editorFromSong(record) {
  return { title: record.title ?? '', copyright: record.copyright ?? '', lyrics: record.stanzas.map(s => s.lyrics).join('\n\n') };
}

/**
 * The SongRecord to save. `previous` is the record the editor was loaded from (or null for a new song); `themeId` is a theme that
 * exists in the library (or null). Stanza ids follow the text (unchanged blocks), then position (edited blocks).
 */
export function songFromEditor({ title, copyright, lyrics }, previous, themeId, newId = uuid) {
  const blocks = blocksOf(lyrics);
  const old = previous?.stanzas ?? [];

  // Which old stanza does each block continue? A block whose text is unchanged keeps its stanza wherever it moved to (so the
  // merge sees "moved", not "rewritten"); the blocks left over are taken to be edits of the old stanzas left over, in order.
  const match = new Array(blocks.length).fill(-1);
  const used = new Set();
  blocks.forEach((text, i) => {
    const j = old.findIndex((s, k) => !used.has(k) && s.lyrics.trim() === text);
    if (j >= 0) { match[i] = j; used.add(j); }
  });
  const spare = old.map((_, k) => k).filter(k => !used.has(k));
  blocks.forEach((_, i) => { if (match[i] < 0 && spare.length) match[i] = spare.shift(); });

  const stanzas = blocks.map((text, i) => {
    const o = match[i] >= 0 ? old[match[i]] : null;
    return {
      id: o?.id ?? newId(),
      name: o?.name ?? `Verse ${i + 1}`,
      lyrics: text,
      themeId: o?.themeId ?? EMPTY_GUID,
      colour: o?.colour ?? DEFAULT_COLOUR,
    };
  });
  const ids = stanzas.map(s => s.id);

  let arrangements, arrangement, selected;
  if (previous && ids.length === old.length && ids.every((id, i) => id === old[i].id)) {
    ({ arrangements, arrangement } = previous);
    selected = previous.selectedArrangementId;
  } else {
    const keep = list => list.filter(id => ids.includes(id));
    arrangements = { Standard: ids };
    for (const [name, list] of Object.entries(previous?.arrangements ?? {})) if (name !== 'Standard') arrangements[name] = keep(list);
    arrangement = ids;
    selected = 'Standard';
  }

  return {
    ...(previous ?? {}),
    meta: previous?.meta ?? { id: newId(), version: 0, updatedAt: new Date().toISOString(), deleted: false },
    title, copyright,
    themeId: themeId ?? previous?.themeId ?? EMPTY_GUID,
    stanzas, arrangements, selectedArrangementId: selected, arrangement,
    startOnTitleSlide: previous?.startOnTitleSlide ?? true,
    endOnBlankSlide: previous?.endOnBlankSlide ?? true,
    schemaVersion: 1,
  };
}
