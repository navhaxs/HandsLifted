using System.Text.Json;

namespace HandsLiftedApp.Portal;

/// <summary>Finds the media a record points at, so a client can fetch it ahead of time (the Saturday prefetch).</summary>
public static class MediaRefs
{
    /// <summary>
    /// The <see cref="MediaKind.Server"/> references in a song, theme, font or plan envelope (Drive and Local references are not
    /// fetched from the portal). Other collections, and records that cannot be read, yield nothing.
    /// </summary>
    public static IEnumerable<MediaRef> ServerRefsIn(RecordEnvelope envelope)
    {
        if (envelope.Meta.Deleted) return [];
        try
        {
            var json = envelope.Data.GetRawText();
            IEnumerable<MediaRef?> all = envelope.Collection switch
            {
                "themes" => PortalJson.Deserialize<ThemeRecord>(json) is { } t ? [t.BackgroundGraphic, t.DefaultMotionBackground] : [],
                "songs" => PortalJson.Deserialize<SongRecord>(json) is { } s ? [s.MotionBackground] : [],
                "fonts" => PortalJson.Deserialize<FontRecord>(json) is { } f ? [f.File] : [],
                // announcement / media slots: every picture and video of the group
                "plans" => PortalJson.Deserialize<PlanRecord>(json) is { } p ? (p.Slots ?? []).SelectMany(s => s.Entries).Select(e => (MediaRef?)e.Media).ToList() : [],
                _ => [],
            };
            return all.Where(m => m is { Kind: MediaKind.Server, ServerFileId.Length: > 0 }).Select(m => m!).ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The distinct server references (by media id) across a pull's records.</summary>
    public static IReadOnlyList<MediaRef> ServerRefsIn(IEnumerable<RecordEnvelope> envelopes) =>
        envelopes.SelectMany(ServerRefsIn).GroupBy(m => m.ServerFileId!, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
}
