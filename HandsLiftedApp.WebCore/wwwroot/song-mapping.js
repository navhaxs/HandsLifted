// Page text <-> SongRecord (the Portal contract). Pure functions, tested in test/song-mapping.test.mjs.
//
// The page edits a song as an ordered list of stanzas (blocks separated by a blank line). A loaded record keeps what the page
// cannot edit: stanza names / colours / themes, other arrangements, transition and motion settings. When the number of stanzas is
// unchanged the arrangements stay exactly as loaded; when stanzas were added or removed, "Standard" becomes all stanzas in order and
// other arrangements lose the stanzas that no longer exist.
const EMPTY_GUID = '00000000-0000-0000-0000-000000000000';
const DEFAULT_COLOUR = '#ffd9ecff';

export const blocksOf = lyrics => lyrics.split(/\n\s*\n/).map(s => s.trim()).filter(Boolean);

/** Lyrics text for the editor: one block per stanza, in stanza order. */
export function editorFromSong(record) {
  return { title: record.title ?? '', copyright: record.copyright ?? '', lyrics: record.stanzas.map(s => s.lyrics).join('\n\n') };
}

/**
 * The SongRecord to save. `previous` is the record the editor was loaded from (or null for a new song); `themeId` is a theme that
 * exists in the library (or null). Stanza ids are kept by position.
 */
export function songFromEditor({ title, copyright, lyrics }, previous, themeId, newId = () => crypto.randomUUID()) {
  const blocks = blocksOf(lyrics);
  const old = previous?.stanzas ?? [];
  const stanzas = blocks.map((text, i) => ({
    id: old[i]?.id ?? newId(),
    name: old[i]?.name ?? `Verse ${i + 1}`,
    lyrics: text,
    themeId: old[i]?.themeId ?? EMPTY_GUID,
    colour: old[i]?.colour ?? DEFAULT_COLOUR,
  }));
  const ids = stanzas.map(s => s.id);

  let arrangements, arrangement, selected;
  if (previous && old.length === stanzas.length) {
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
