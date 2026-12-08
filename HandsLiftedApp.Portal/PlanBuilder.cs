using System.Globalization;
using System.Text.RegularExpressions;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Portal;

/// <summary>A slot that did not become a playlist item, and why (shown to the user instead of silently dropping it).</summary>
public sealed record SlotIssue(Guid SlotId, string Title, string Reason);

public sealed record PlanBuildResult(IReadOnlyList<Item> Items, IReadOnlyList<SlotIssue> Issues);

/// <summary>
/// Turns a <see cref="PlanRecord"/> into the playlist item list the desktop already understands. There is deliberately no
/// conversion of existing playlists into plans: a plan is the source in the portal workflow, and the playlist is built from it.
/// Song, heading, scripture and (announcement / media) slots are built; talk slots are not yet. An Announcement or Media slot
/// becomes one <see cref="MediaGroupItem"/> (the slot title is the group's title) holding a <see cref="MediaGroupItem.MediaItem"/>
/// per entry, in order, with the entry's caption and the slot's loop / auto-advance settings. The item's UUID is the slot id, so
/// rebuilding a changed plan keeps item identity (undo, navigation) stable.
/// </summary>
public static class PlanBuilder
{
    /// <param name="media">Turns each entry's <see cref="MediaRef"/> into this computer's file path (the media cache or the Drive
    /// folder). The default map uses the ref's name as the path, which only suits tests.</param>
    public static PlanBuildResult Build(PlanRecord plan, string defaultScriptureTranslation = "", MediaPathMap? media = null)
    {
        media ??= MediaPathMap.Default;
        var items = new List<Item>();
        var issues = new List<SlotIssue>();

        foreach (var slot in plan.Slots.OrderBy(s => s.Order))
        {
            switch (slot.Type)
            {
                case SlotType.Song:
                    if (slot.SongId is not { } songId || songId == Guid.Empty)
                    {
                        issues.Add(new SlotIssue(slot.Id, slot.Title, "No song chosen."));
                        break;
                    }

                    items.Add(new SongItemReference { UUID = slot.Id, Title = slot.Title, SongId = songId });
                    break;

                case SlotType.Heading:
                    items.Add(new SectionHeadingItem { UUID = slot.Id, Title = slot.Title });
                    break;

                case SlotType.Scripture:
                    if (!ScriptureReference.TryParse(slot.Content, out var reference))
                    {
                        issues.Add(new SlotIssue(slot.Id, slot.Title,
                            string.IsNullOrWhiteSpace(slot.Content) ? "No scripture reference." : $"Cannot read the reference '{slot.Content}'."));
                        break;
                    }

                    items.Add(new ScriptureItem
                    {
                        UUID = slot.Id, Title = string.IsNullOrWhiteSpace(slot.Title) ? slot.Content!.Trim() : slot.Title, Translation = defaultScriptureTranslation, Book = reference.Book,
                        StartChapter = reference.StartChapter, StartVerse = reference.StartVerse,
                        EndChapter = reference.EndChapter, EndVerse = reference.EndVerse,
                        Design = slot.ThemeId ?? Guid.Empty,
                    });
                    break;

                case SlotType.Announcement:
                case SlotType.Media:
                    if (slot.Entries.Count == 0)
                    {
                        issues.Add(new SlotIssue(slot.Id, slot.Title, "No pictures or videos added."));
                        break;
                    }

                    var group = new MediaGroupItem
                    {
                        UUID = slot.Id,
                        Title = string.IsNullOrWhiteSpace(slot.Title) ? slot.Type.ToString() : slot.Title,
                        IsLooping = slot.Loop,
                    };
                    if (slot.AutoAdvanceSeconds is > 0)
                    {
                        group.AutoAdvanceTimer.IsEnabled = true;
                        group.AutoAdvanceTimer.IntervalSeconds = slot.AutoAdvanceSeconds.Value;
                    }

                    foreach (var entry in slot.Entries)
                    {
                        var path = media.Path(entry.Media);
                        if (string.IsNullOrWhiteSpace(path))
                        {
                            issues.Add(new SlotIssue(slot.Id, slot.Title, $"'{entry.Media.Name}' has no file on this computer."));
                            continue;
                        }

                        group.Items.Add(new MediaGroupItem.MediaItem
                        {
                            SourceMediaFilePath = path,
                            Meta = new MediaGroupItem.MediaItem.MediaItemMeta { Text = string.IsNullOrWhiteSpace(entry.Caption) ? null : entry.Caption },
                        });
                    }

                    if (group.Items.Count > 0) items.Add(group);
                    break;

                default:
                    issues.Add(new SlotIssue(slot.Id, slot.Title, $"{slot.Type} slots are not built into playlists yet."));
                    break;
            }
        }

        return new PlanBuildResult(items, issues);
    }
}

/// <summary>A passage such as "John 3:16", "1 John 3:16-18", "Psalm 23" or "Romans 8:1-9:2".</summary>
public sealed record ScriptureReference(string Book, int StartChapter, int StartVerse, int EndChapter, int EndVerse)
{
    // Book (may start with a number), then chapter[:verse][-[chapter:]verse]. A bare chapter means the whole chapter (verse 1 .. 999).
    private static readonly Regex Pattern = new(
        @"^\s*(?<book>(?:[1-3]\s*)?[A-Za-z][A-Za-z .]*?)\s+(?<c1>\d+)(?::(?<v1>\d+))?(?:\s*[-–]\s*(?:(?<c2>\d+):)?(?<v2>\d+))?\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public const int WholeChapterEndVerse = 999;

    public static bool TryParse(string? text, out ScriptureReference reference)
    {
        reference = null!;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var m = Pattern.Match(text);
        if (!m.Success) return false;

        var book = Regex.Replace(m.Groups["book"].Value.Trim(), @"\s+", " ");
        var c1 = Int(m.Groups["c1"]);
        var hasV1 = m.Groups["v1"].Success;
        var v1 = hasV1 ? Int(m.Groups["v1"]) : 1;
        int c2, v2;

        if (!m.Groups["v2"].Success)
        {
            (c2, v2) = hasV1 ? (c1, v1) : (c1, WholeChapterEndVerse); // "John 3:16" or "Psalm 23"
        }
        else if (m.Groups["c2"].Success)
        {
            (c2, v2) = (Int(m.Groups["c2"]), Int(m.Groups["v2"])); // "Romans 8:1-9:2"
        }
        else if (hasV1)
        {
            (c2, v2) = (c1, Int(m.Groups["v2"])); // "John 3:16-18"
        }
        else
        {
            (c2, v2) = (Int(m.Groups["v2"]), WholeChapterEndVerse); // "Psalm 23-24" = chapters 23..24
        }

        if (c1 < 1 || v1 < 1 || c2 < c1 || v2 < 1 || (c2 == c1 && v2 < v1)) return false;
        reference = new ScriptureReference(book, c1, v1, c2, v2);
        return true;
    }

    private static int Int(Group g) => int.Parse(g.Value, CultureInfo.InvariantCulture);
}
