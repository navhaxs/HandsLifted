namespace HandsLiftedApp.Portal;

/// <summary>Which copy to keep for one part of a record when both sides changed it.</summary>
public enum MergeSide { Mine, Theirs }

/// <summary>One part (a stanza's lyrics, the title, a theme's font size...) that both sides changed to different things.
/// <see cref="Key"/> is stable (used to pass choices back); <see cref="Mine"/> / <see cref="Theirs"/> are what to show a person.</summary>
public sealed record PartConflict(string Key, string Label, string Mine, string Theirs);

/// <summary>
/// The outcome of a three-way merge. <see cref="Merged"/> carries the portal's <c>Meta</c>; where a part is in
/// <see cref="Conflicts"/> it holds the side chosen for it (mine unless the caller said otherwise). <see cref="TookTheirs"/> /
/// <see cref="KeptMine"/> name the parts only one side had changed.
/// </summary>
public sealed record MergeResult<T>(
    T Merged, IReadOnlyList<PartConflict> Conflicts, IReadOnlyList<string> TookTheirs, IReadOnlyList<string> KeptMine);

/// <summary>
/// Three-way merge of two edited copies of a song or theme against the copy both started from (the base). It is state based:
/// nothing is tracked while people edit; each part is compared across the three copies. A part changed on one side only takes
/// that change; a part changed on both sides to different values is a conflict, and only that part. Stanzas are matched by
/// their id, so "verse 2 edited here, verse 3 edited there" merges cleanly. No clocks are involved. Pure and UI-free so the
/// desktop and the web core merge identically.
/// </summary>
public static class RecordMerge
{
    public static MergeResult<SongRecord> Song(
        SongRecord baseCopy, SongRecord mine, SongRecord theirs, IReadOnlyDictionary<string, MergeSide>? choices = null)
    {
        var mg = new Merger(choices);
        var title = mg.Pick("title", "Title", baseCopy.Title, mine.Title, theirs.Title);
        var copyright = mg.Pick("copyright", "Copyright", baseCopy.Copyright, mine.Copyright, theirs.Copyright);
        var theme = mg.Pick("theme", "Theme", baseCopy.ThemeId, mine.ThemeId, theirs.ThemeId);
        var start = mg.Pick("startTitle", "Start on title slide", baseCopy.StartOnTitleSlide, mine.StartOnTitleSlide, theirs.StartOnTitleSlide);
        var end = mg.Pick("endBlank", "End on blank slide", baseCopy.EndOnBlankSlide, mine.EndOnBlankSlide, theirs.EndOnBlankSlide);
        var motion = mg.Pick("motion", "Motion background", baseCopy.MotionBackground, mine.MotionBackground, theirs.MotionBackground,
            show: Media);
        var transition = mg.Pick("transition", "Slide transition", baseCopy.SlideTransitionDurationMs, mine.SlideTransitionDurationMs,
            theirs.SlideTransitionDurationMs);

        // stanzas, matched by id
        var by = new[] { baseCopy, mine, theirs }.Select(s => s.Stanzas.ToDictionary(x => x.Id)).ToArray();
        var ids = by.SelectMany(d => d.Keys).Distinct().ToList();
        var stanzas = new Dictionary<Guid, StanzaRecord>();
        foreach (var id in ids)
        {
            by[0].TryGetValue(id, out var b);
            by[1].TryGetValue(id, out var m);
            by[2].TryGetValue(id, out var t);
            var merged = MergeStanza(mg, id, b, m, t);
            if (merged != null) stanzas[id] = merged;
        }

        var names = ids.ToDictionary(id => id, id => StanzaLabel((by[2].GetValueOrDefault(id) ?? by[1].GetValueOrDefault(id) ?? by[0][id])));
        string Show(IReadOnlyList<Guid>? list) => list == null ? "(none)" : string.Join(" > ", list.Select(i => names.GetValueOrDefault(i, "?")));

        // order is compared over the stanzas all three copies started from, so two people each adding a stanza is no conflict;
        // the added ones are then slotted in after the stanza that preceded them where they were added
        var common = baseCopy.Stanzas.Select(s => s.Id).Where(stanzas.ContainsKey).ToHashSet();
        var order = mg.Pick("stanzaOrder", "Order of stanzas in the editor",
            Only(baseCopy.Stanzas.Select(s => s.Id), common), Only(mine.Stanzas.Select(s => s.Id), common),
            Only(theirs.Stanzas.Select(s => s.Id), common), Same, Show);
        var ordered = Complete(order, stanzas.Keys, theirs.Stanzas.Select(s => s.Id).ToList(), mine.Stanzas.Select(s => s.Id).ToList());

        var arrangement = Clean(mg.Pick<IReadOnlyList<Guid>>("arrangement", "Arrangement (order of stanzas in the song)",
            baseCopy.Arrangement, mine.Arrangement, theirs.Arrangement, Same, Show), stanzas);

        var arrangements = new Dictionary<string, IReadOnlyList<Guid>>();
        foreach (var key in theirs.Arrangements.Keys.Concat(mine.Arrangements.Keys).Concat(baseCopy.Arrangements.Keys).Distinct())
        {
            var merged = mg.Pick<IReadOnlyList<Guid>?>("arrangement:" + key, $"Arrangement \"{key}\"",
                baseCopy.Arrangements.GetValueOrDefault(key), mine.Arrangements.GetValueOrDefault(key),
                theirs.Arrangements.GetValueOrDefault(key), Same, v => v == null ? "(deleted)" : Show(v));
            if (merged != null) arrangements[key] = Clean(merged, stanzas);
        }

        var selected = mg.Pick("selectedArrangement", "Selected arrangement",
            baseCopy.SelectedArrangementId, mine.SelectedArrangementId, theirs.SelectedArrangementId, show: v => v ?? "(none)");

        var song = new SongRecord(theirs.Meta, title, copyright, theme, ordered.Select(i => stanzas[i]).ToList(), arrangements,
            selected, arrangement, start, end, motion, transition, theirs.SchemaVersion);
        return mg.Result(song);
    }

    public static MergeResult<ThemeRecord> Theme(
        ThemeRecord b, ThemeRecord m, ThemeRecord t, IReadOnlyDictionary<string, MergeSide>? choices = null)
    {
        var mg = new Merger(choices);
        var theme = new ThemeRecord(
            t.Meta,
            mg.Pick("name", "Name", b.Name, m.Name, t.Name),
            mg.Pick("type", "Type", b.Type, m.Type, t.Type),
            mg.Pick("backgroundMode", "Background mode", b.BackgroundMode, m.BackgroundMode, t.BackgroundMode),
            mg.Pick("fontFamily", "Font", b.FontFamily, m.FontFamily, t.FontFamily),
            mg.Pick("fontWeight", "Font weight", b.FontWeight, m.FontWeight, t.FontWeight),
            mg.Pick("fontStyle", "Font style", b.FontStyle, m.FontStyle, t.FontStyle),
            mg.Pick("textColour", "Text colour", b.TextColour, m.TextColour, t.TextColour),
            mg.Pick("textAlignment", "Text alignment", b.TextAlignment, m.TextAlignment, t.TextAlignment),
            mg.Pick("titleTextAlignment", "Title alignment", b.TitleTextAlignment, m.TitleTextAlignment, t.TitleTextAlignment),
            mg.Pick("copyrightTextAlignment", "Copyright alignment", b.CopyrightTextAlignment, m.CopyrightTextAlignment, t.CopyrightTextAlignment),
            mg.Pick("titleVerticalAlignment", "Title vertical alignment", b.TitleVerticalAlignment, m.TitleVerticalAlignment, t.TitleVerticalAlignment),
            mg.Pick("backgroundColour", "Background colour", b.BackgroundColour, m.BackgroundColour, t.BackgroundColour),
            mg.Pick("fontSize", "Font size", b.FontSize, m.FontSize, t.FontSize),
            mg.Pick("titleFontSize", "Title font size", b.TitleFontSize, m.TitleFontSize, t.TitleFontSize),
            mg.Pick("copyrightFontSize", "Copyright font size", b.CopyrightFontSize, m.CopyrightFontSize, t.CopyrightFontSize),
            mg.Pick("lineHeightEm", "Line height", b.LineHeightEm, m.LineHeightEm, t.LineHeightEm),
            mg.Pick("autofitEnabled", "Shrink text to fit", b.AutofitEnabled, m.AutofitEnabled, t.AutofitEnabled),
            mg.Pick("autofitMin", "Smallest shrink (fit)", b.AutofitMinFontSizeRatio, m.AutofitMinFontSizeRatio, t.AutofitMinFontSizeRatio),
            mg.Pick("scriptureShrink", "Scripture shrink", b.ScriptureMaxShrinkRatio, m.ScriptureMaxShrinkRatio, t.ScriptureMaxShrinkRatio),
            mg.Pick("backgroundGraphic", "Background picture", b.BackgroundGraphic, m.BackgroundGraphic, t.BackgroundGraphic, show: Media),
            mg.Pick("backgroundOpacity", "Background opacity", b.BackgroundOpacity, m.BackgroundOpacity, t.BackgroundOpacity),
            mg.Pick("motionSpeed", "Motion background speed", b.MotionBackgroundSpeed, m.MotionBackgroundSpeed, t.MotionBackgroundSpeed),
            mg.Pick("defaultMotion", "Default motion background", b.DefaultMotionBackground, m.DefaultMotionBackground, t.DefaultMotionBackground, show: Media),
            mg.Pick("shadow", "Drop shadow", b.DropShadowEnabled, m.DropShadowEnabled, t.DropShadowEnabled),
            mg.Pick("shadowX", "Shadow offset X", b.DropShadowOffsetX, m.DropShadowOffsetX, t.DropShadowOffsetX),
            mg.Pick("shadowY", "Shadow offset Y", b.DropShadowOffsetY, m.DropShadowOffsetY, t.DropShadowOffsetY),
            mg.Pick("shadowBlur", "Shadow blur", b.DropShadowBlurRadius, m.DropShadowBlurRadius, t.DropShadowBlurRadius),
            mg.Pick("shadowColour", "Shadow colour", b.DropShadowColour, m.DropShadowColour, t.DropShadowColour),
            t.SchemaVersion);
        return mg.Result(theme);
    }

    private static StanzaRecord? MergeStanza(Merger mg, Guid id, StanzaRecord? b, StanzaRecord? m, StanzaRecord? t)
    {
        var key = "stanza:" + id;
        if (b != null && m != null && t != null)
        {
            // present everywhere: merge field by field, so lyrics edited here and colour changed there both survive
            var label = StanzaLabel(t);
            return new StanzaRecord(id,
                mg.Pick(key + ":name", $"{label}: name", b.Name, m.Name, t.Name),
                mg.Pick(key + ":lyrics", $"{label}: lyrics", b.Lyrics, m.Lyrics, t.Lyrics),
                mg.Pick(key + ":theme", $"{label}: theme", b.ThemeId, m.ThemeId, t.ThemeId),
                mg.Pick(key + ":colour", $"{label}: colour", b.Colour, m.Colour, t.Colour));
        }

        // added or deleted on a side: the whole stanza goes one way or the other
        var any = t ?? m ?? b!;
        return mg.Pick(key, StanzaLabel(any), b, m, t, show: s => s == null ? "(deleted)" : $"{s.Name}: {s.Lyrics}");
    }

    private static string StanzaLabel(StanzaRecord s)
    {
        var first = s.Lyrics.Split('\n', 2)[0].Trim();
        if (first.Length > 28) first = first[..28] + "...";
        return first.Length == 0 ? $"Stanza \"{s.Name}\"" : $"Stanza \"{s.Name}\" ({first})";
    }

    private static string Media(MediaRef? r) => r == null ? "(none)" : r.Name;

    private static bool Same(IReadOnlyList<Guid>? a, IReadOnlyList<Guid>? b) =>
        a == null || b == null ? a == null && b == null : a.SequenceEqual(b);

    private static IReadOnlyList<Guid> Only(IEnumerable<Guid> ids, ISet<Guid> keep) => ids.Where(keep.Contains).ToList();

    private static IReadOnlyList<Guid> Clean(IReadOnlyList<Guid> list, Dictionary<Guid, StanzaRecord> keep) =>
        list.Where(keep.ContainsKey).ToList();

    /// <summary>The chosen order plus any kept stanza it lacks (added by the other side), each placed after the stanza that
    /// came before it where it was added.</summary>
    private static List<Guid> Complete(IReadOnlyList<Guid> chosen, IEnumerable<Guid> keep, List<Guid> theirs, List<Guid> mine)
    {
        var result = chosen.ToList();
        foreach (var id in keep.Where(k => !result.Contains(k)).OrderBy(k => theirs.Contains(k) ? theirs.IndexOf(k) : mine.IndexOf(k)).ToList())
        {
            var source = theirs.Contains(id) ? theirs : mine;
            var before = source.Take(source.IndexOf(id)).Where(result.Contains).ToList();
            result.Insert(before.Count == 0 ? 0 : result.IndexOf(before[^1]) + 1, id);
        }

        return result;
    }

    private sealed class Merger(IReadOnlyDictionary<string, MergeSide>? choices)
    {
        private readonly List<PartConflict> _conflicts = new();
        private readonly List<string> _tookTheirs = new();
        private readonly List<string> _keptMine = new();

        public MergeResult<T> Result<T>(T merged) => new(merged, _conflicts, _tookTheirs, _keptMine);

        /// <summary>One part: the same on both sides, changed on one side only (that change wins), or changed on both (a
        /// conflict; resolved to the caller's choice, mine by default).</summary>
        public T Pick<T>(string key, string label, T b, T m, T t, Func<T, T, bool>? eq = null, Func<T, string>? show = null)
        {
            eq ??= EqualityComparer<T>.Default.Equals;
            if (eq(m, t)) return m;
            if (eq(m, b)) { _tookTheirs.Add(label); return t; }
            if (eq(t, b)) { _keptMine.Add(label); return m; }
            show ??= v => v?.ToString() ?? "";
            _conflicts.Add(new PartConflict(key, label, show(m), show(t)));
            return choices != null && choices.TryGetValue(key, out var side) && side == MergeSide.Theirs ? t : m;
        }
    }
}
