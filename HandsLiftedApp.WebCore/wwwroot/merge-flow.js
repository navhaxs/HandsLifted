// Saving with the concurrency rules, and what to do when the server refuses because someone saved a newer version meanwhile.
// Pure (no DOM, no fetch): the page passes in how to push, how to merge and how to ask, so this is tested in test/merge-flow.test.mjs.
//
// The server only accepts a push whose version is the stored one. On a refusal it sends its current copy. We then merge three
// copies part by part with the shared .NET code: the BASE (the record this edit started from), MINE (what the page wants to save)
// and THEIRS (the server's copy). Parts changed on one side only are taken without asking; only a part both sides changed to
// different things is put to the person. The merge is pushed with the server's version and, since someone may save yet again
// meanwhile, the whole thing repeats a few times.
//
//   push(collection, record, version) -> {outcome:'Accepted', newVersion} | {outcome:'Rejected', message, serverCopy}
//   merge(kind, base, mine, theirs, choices?) -> {merged, conflicts:[{key,label,mine,theirs}], tookTheirs:[], keptMine:[]}
//   ask(conflicts) -> {key: 'mine'|'theirs'} | null (cancelled)
//
// Resolves {ok:true, version, record, merged, notes} (record = what is now on the server) or {ok:false, message?, cancelled?, noBase?, serverCopy?}.
export async function pushWithMerge({ push, merge, ask }, collection, kind, record, version, base, maxRounds = 3) {
  let mine = record, v = version, b = base, merged = false;
  const notes = [];

  for (let round = 0; round < maxRounds; round++) {
    const result = await push(collection, mine, v);
    if (result.outcome === 'Accepted') return { ok: true, version: result.newVersion, record: mine, merged, notes };
    if (!result.serverCopy) return { ok: false, message: result.message ?? 'Rejected.' };

    // nothing to merge against (the record was not loaded from the server): the caller may offer to overwrite
    if (!b) return { ok: false, noBase: true, serverCopy: result.serverCopy };

    const theirs = result.serverCopy;
    let m = await merge(kind, b, mine, theirs.data);
    if (m.conflicts.length > 0) {
      const choices = await ask(m.conflicts);
      if (!choices) return { ok: false, cancelled: true };
      m = await merge(kind, b, mine, theirs.data, choices);
    }
    if (m.tookTheirs.length > 0) notes.push(`took the other version's ${m.tookTheirs.join(', ')}`);
    if (m.keptMine.length > 0) notes.push(`kept your ${m.keptMine.join(', ')}`);
    mine = m.merged;
    b = theirs.data;
    v = theirs.meta.version;
    merged = true;
  }

  return { ok: false, message: 'It kept changing on the server while merging. Try saving again.' };
}

/** The choices the dialog collected: one entry per conflicting part, 'mine' unless the person picked the other. */
export function choicesFrom(conflicts, valueOf) {
  return Object.fromEntries(conflicts.map(c => [c.key, valueOf(c.key) === 'theirs' ? 'theirs' : 'mine']));
}
