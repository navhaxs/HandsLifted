using System.Text.Json;
using HandsLiftedApp.Portal;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Portal.Tests;

[TestClass]
public class PortalContractTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    private static string Sample(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", name));

    private static RecordMeta Meta(int version = 1) => new(Guid.Parse("5b0f2f0e-6a45-4d4c-9d3b-0a1c1d6e7a10"), version, T);

    private static T RoundTrip<T>(T value) where T : notnull =>
        PortalJson.Deserialize<T>(PortalJson.Serialize(value))!;

    [TestMethod]
    public void RecordMeta_RoundTrips()
    {
        var m = new RecordMeta(Guid.NewGuid(), 7, T, Deleted: true);
        Assert.AreEqual(m, RoundTrip(m));
    }

    [TestMethod]
    public void MediaRef_RoundTrips_AndOmitsNulls()
    {
        var drive = new MediaRef(MediaKind.Drive, "bg.mp4", "abc", "1AbC", "Motion/bg.mp4");
        Assert.AreEqual(drive, RoundTrip(drive));

        var local = new MediaRef(MediaKind.Local, "logo.png");
        var json = PortalJson.Serialize(local);
        Assert.AreEqual(local, PortalJson.Deserialize<MediaRef>(json));
        Assert.IsFalse(json.Contains("driveFileId"), "null fields are not written: " + json);
        Assert.IsTrue(json.Contains("\"kind\":\"Local\""), "enums are written by name: " + json);
    }

    [TestMethod]
    public void FontRecord_RoundTrips()
    {
        var f = new FontRecord(Meta(), "Garamond", 400, true, FontSource.Custom, "Licensed to the church",
            new MediaRef(MediaKind.Server, "g.ttf", ServerFileId: "f1"));
        Assert.AreEqual(f, RoundTrip(f));
    }

    [TestMethod]
    public void FontRecord_RequiresLicenceNote()
    {
        var f = new FontRecord(Meta(), "Garamond", 400, false, FontSource.Custom, " ", new MediaRef(MediaKind.Server, "g.ttf"));
        CollectionAssert.AreEqual(new[] { "LicenseNote is required." }, f.Validate().ToArray());
    }

    [TestMethod]
    public void PlanRecord_RoundTrips_WithSlots()
    {
        var plan = new PlanRecord(Meta(), new DateOnly(2026, 12, 6), "Sunday", new[]
        {
            new SlotRecord(Guid.NewGuid(), SlotType.Song, 1, "Opening", "Anna", SlotStatus.Ready, Guid.NewGuid(), Guid.NewGuid()),
            new SlotRecord(Guid.NewGuid(), SlotType.Media, 2, "Video", Media: new MediaRef(MediaKind.Drive, "v.mp4")),
        });
        var back = RoundTrip(plan);
        Assert.AreEqual(plan.Meta, back.Meta);
        Assert.AreEqual(plan.Date, back.Date);
        CollectionAssert.AreEqual(plan.Slots.ToArray(), back.Slots.ToArray());
    }

    [TestMethod]
    public void Envelope_CarriesRawData_ThroughPullAndPush()
    {
        var data = JsonDocument.Parse("{\"family\":\"X\",\"n\":[1,2]}").RootElement.Clone();
        var env = new RecordEnvelope("fonts", Meta(2), data);

        var pull = RoundTrip(new PullResponse(T, new[] { env }));
        Assert.AreEqual(T, pull.ServerTime);
        Assert.AreEqual("fonts", pull.Records[0].Collection);
        Assert.AreEqual("{\"family\":\"X\",\"n\":[1,2]}", pull.Records[0].Data.GetRawText());

        var push = RoundTrip(new PushRequest(new[] { env }));
        Assert.AreEqual(2, push.Records[0].Meta.Version);

        var req = RoundTrip(new PullRequest(T, new[] { "songs", "themes" }));
        Assert.AreEqual(T, req.Since);
        CollectionAssert.AreEqual(new[] { "songs", "themes" }, req.Collections!.ToArray());
    }

    [TestMethod]
    public void PushResult_RoundTrips_AcceptedAndRejectedWithServerCopy()
    {
        var copy = new RecordEnvelope("plans", Meta(5), JsonDocument.Parse("{}").RootElement.Clone());
        var result = new PushResult(new[]
        {
            new PushItemResult(Guid.NewGuid(), PushOutcome.Accepted, NewVersion: 4),
            new PushItemResult(Guid.NewGuid(), PushOutcome.Rejected, ServerCopy: copy, Message: "newer"),
        });
        var back = RoundTrip(result);
        Assert.AreEqual(PushOutcome.Accepted, back.Results[0].Outcome);
        Assert.AreEqual(4, back.Results[0].NewVersion);
        Assert.AreEqual(PushOutcome.Rejected, back.Results[1].Outcome);
        Assert.AreEqual(5, back.Results[1].ServerCopy!.Meta.Version);
    }

    // ---- committed sample JSON (what the server/web will send); unknown fields must be tolerated ----

    [TestMethod]
    public void Sample_Font_Parses_AndIgnoresUnknownFields()
    {
        var f = PortalJson.Deserialize<FontRecord>(Sample("font.json"))!;
        Assert.AreEqual("Playfair Display", f.Family);
        Assert.AreEqual(700, f.Weight);
        Assert.AreEqual(FontSource.Google, f.Source);
        Assert.AreEqual(MediaKind.Server, f.File.Kind);
        Assert.AreEqual(3, f.Meta.Version);
        Assert.AreEqual(0, f.Validate().Count);
    }

    [TestMethod]
    public void Sample_Plan_Parses()
    {
        var p = PortalJson.Deserialize<PlanRecord>(Sample("plan.json"))!;
        Assert.AreEqual(new DateOnly(2026, 12, 6), p.Date);
        Assert.AreEqual(3, p.Slots.Count);
        Assert.AreEqual(SlotType.Song, p.Slots[0].Type);
        Assert.AreEqual(Guid.Parse("11111111-1111-1111-1111-111111111111"), p.Slots[0].SongId);
        Assert.AreEqual(SlotStatus.Empty, p.Slots[2].Status, "missing status takes the default");
        Assert.AreEqual("Videos/announce.mp4", p.Slots[2].Media!.DriveRelativePath);
        Assert.IsFalse(p.Meta.Deleted);
    }

    [TestMethod]
    public void Sample_PullResponse_Parses()
    {
        var r = PortalJson.Deserialize<PullResponse>(Sample("pull-response.json"))!;
        Assert.AreEqual(1, r.Records.Count);
        Assert.AreEqual("fonts", r.Records[0].Collection);
        Assert.AreEqual("Playfair Display", r.Records[0].Data.GetProperty("family").GetString());
    }

    [TestMethod]
    public void Sample_PushResult_Parses()
    {
        var r = PortalJson.Deserialize<PushResult>(Sample("push-result.json"))!;
        Assert.AreEqual(2, r.Results.Count);
        Assert.AreEqual(4, r.Results[0].NewVersion);
        Assert.AreEqual(PushOutcome.Rejected, r.Results[1].Outcome);
        Assert.AreEqual("plans", r.Results[1].ServerCopy!.Collection);
    }

    [TestMethod]
    public void EveryContractType_IsRegisteredInTheJsonContext()
    {
        // A new record added to Records.cs but not to PortalJsonContext fails at runtime in WASM (no reflection fallback).
        var records = typeof(RecordMeta).Assembly.GetTypes()
            .Where(t => t.Namespace == "HandsLiftedApp.Portal" && t.IsSealed && t.Name.EndsWith("Record") || t.Name is "RecordMeta" or "MediaRef" or "RecordEnvelope" or "PullRequest" or "PullResponse" or "PushRequest" or "PushResult");
        foreach (var t in records)
            Assert.IsNotNull(PortalJsonContext.Default.GetTypeInfo(t), t.Name + " missing from PortalJsonContext");
    }

    [TestMethod]
    public void PortalProject_HasNoAvaloniaReference()
    {
        var names = typeof(RecordMeta).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "");
        Assert.IsFalse(names.Any(n => n.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase)));
    }
}
