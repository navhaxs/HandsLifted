using System.Text.Json;

namespace HandsLiftedApp.Portal;

/// <summary>
/// Header carried by every synced record. Ids are client-generated UUIDs so the desktop can create records offline.
/// <see cref="Version"/> is a per-record counter the server increments on each accepted write (the optimistic-concurrency
/// token: a push that does not carry the server's current version is rejected with the server copy).
/// </summary>
public sealed record RecordMeta(Guid Id, int Version, DateTimeOffset UpdatedAt, bool Deleted = false);

public enum MediaKind { Drive, Server, Local }

/// <summary>
/// Where a media file lives. Large media (motion backgrounds, video) are on Google Drive; the desktop keeps using the Drive
/// mount, so <see cref="DriveRelativePath"/> is the path under the mount root. <see cref="Md5"/> lets the Saturday check
/// detect a changed or corrupt file.
/// </summary>
public sealed record MediaRef(
    MediaKind Kind,
    string Name,
    string? Md5 = null,
    string? DriveFileId = null,
    string? DriveRelativePath = null,
    string? ServerFileId = null);

public enum FontSource { Google, Custom }

public sealed record FontRecord(
    RecordMeta Meta,
    string Family,
    int Weight,
    bool Italic,
    FontSource Source,
    string LicenseNote,
    MediaRef File,
    int SchemaVersion = 1)
{
    /// <summary>A custom or Google font must say where its licence comes from; returns the problems (empty = valid).</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Family)) problems.Add("Family is required.");
        if (string.IsNullOrWhiteSpace(LicenseNote)) problems.Add("LicenseNote is required.");
        if (Weight is < 1 or > 1000) problems.Add("Weight must be 1-1000.");
        return problems;
    }
}

/// <remarks><c>Announcement</c> is no longer offered: it is the same MediaGroupItem as <c>Media</c>. It stays in the enum only so plans
/// saved earlier still load; the builder treats it as Media and the web page rewrites it to Media when the plan is opened.</remarks>
public enum SlotType { Song, Talk, Announcement, Media, Scripture, Heading }

public enum SlotStatus { Empty, Draft, Ready }

/// <summary>One picture or video inside an Announcement / Media slot, with an optional caption. The slot is a group of these
/// (on the desktop a <c>MediaGroupItem</c>, one <c>MediaItem</c> per entry). <see cref="Id"/> is stable so edits and re-orders
/// are tracked per entry.</summary>
public sealed record SlotMediaItem(Guid Id, MediaRef Media, string? Caption = null);

/// <summary>One item of a service plan. <see cref="SongId"/>/<see cref="ThemeId"/> point at library records;
/// <see cref="Content"/> is free text (a scripture reference, heading text, notes).
/// An Announcement or Media slot is a titled group of pictures and videos: <see cref="MediaItems"/> in order (a group such as
/// "Church announcements" holding "Church camp", "Christmas services", "Mission spot"), shown <see cref="Loop"/>ed and/or
/// advancing by itself every <see cref="AutoAdvanceSeconds"/>. <see cref="Media"/> is the older single-file form: it counts as a
/// one-entry group when <see cref="MediaItems"/> is empty.</summary>
public sealed record SlotRecord(
    Guid Id,
    SlotType Type,
    int Order,
    string Title,
    string? Owner = null,
    SlotStatus Status = SlotStatus.Empty,
    Guid? SongId = null,
    Guid? ThemeId = null,
    string? Content = null,
    MediaRef? Media = null,
    IReadOnlyList<SlotMediaItem>? MediaItems = null,
    bool Loop = false,
    double? AutoAdvanceSeconds = null)
{
    /// <summary>The group's entries in order: <see cref="MediaItems"/>, or the legacy single <see cref="Media"/> as one entry.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<SlotMediaItem> Entries =>
        MediaItems is { Count: > 0 } ? MediaItems
        : Media != null ? [new SlotMediaItem(Id, Media)]
        : [];
}

public sealed record PlanRecord(
    RecordMeta Meta,
    DateOnly Date,
    string Name,
    IReadOnlyList<SlotRecord> Slots,
    int SchemaVersion = 1);

/// <summary>A record of any collection in transit: its collection name, header and content as raw JSON (the typed
/// record for that collection), so one pull/push message can carry songs, themes, fonts and plans together.</summary>
public sealed record RecordEnvelope(string Collection, RecordMeta Meta, JsonElement Data);

/// <summary>Ask for everything changed after <see cref="Since"/> (null = everything) in the named collections (null = all).</summary>
public sealed record PullRequest(DateTimeOffset? Since = null, IReadOnlyList<string>? Collections = null, int SchemaVersion = 1);

public sealed record PullResponse(DateTimeOffset ServerTime, IReadOnlyList<RecordEnvelope> Records, int SchemaVersion = 1);

public sealed record PushRequest(IReadOnlyList<RecordEnvelope> Records, int SchemaVersion = 1);

public enum PushOutcome { Accepted, Rejected }

/// <summary>Per-record push result. Accepted: <see cref="NewVersion"/> is the version now on the server. Rejected (e.g. the
/// server copy is newer): <see cref="ServerCopy"/> is that copy so the client can merge or let the user pick.</summary>
public sealed record PushItemResult(
    Guid Id,
    PushOutcome Outcome,
    int? NewVersion = null,
    RecordEnvelope? ServerCopy = null,
    string? Message = null);

public sealed record PushResult(IReadOnlyList<PushItemResult> Results, int SchemaVersion = 1);
