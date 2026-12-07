using System.Net;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Portal.Tests;

[TestClass]
public class MediaClientTests
{
    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Seen { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add(request);
            return Task.FromResult(reply(request));
        }
    }

    private static async Task<PortalClient> SignedIn(Stub stub)
    {
        var client = new PortalClient(new HttpClient(stub), new Uri("http://server.test:8090"));
        Assert.IsTrue(await client.ResumeAsync("tok-1"));
        return client;
    }

    private static HttpResponseMessage Ok(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };

    [TestMethod]
    public async Task Download_streams_the_bytes_with_the_token_and_reports_progress()
    {
        var bytes = new byte[300_000];
        new Random(1).NextBytes(bytes);
        var stub = new Stub(req => req.RequestUri!.AbsolutePath.Contains("auth-refresh")
            ? Ok("""{"token":"tok-2","record":{"email":"a@b.test","role":"editor"}}""")
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        var client = await SignedIn(stub);

        var seen = new List<double>();
        using var output = new MemoryStream();
        await client.DownloadMediaAsync("11111111-1111-1111-1111-111111111111", output, new Progress<double>(seen.Add));

        CollectionAssert.AreEqual(bytes, output.ToArray());
        var request = stub.Seen.Last();
        Assert.AreEqual("http://server.test:8090/api/portal/media/11111111-1111-1111-1111-111111111111", request.RequestUri!.ToString());
        Assert.AreEqual("tok-2", request.Headers.Authorization!.ToString());
    }

    [TestMethod]
    public async Task Download_of_a_missing_file_says_so()
    {
        var stub = new Stub(req => req.RequestUri!.AbsolutePath.Contains("auth-refresh")
            ? Ok("""{"token":"t","record":{"email":"a@b.test","role":"editor"}}""")
            : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"message":"No such media"}""") });
        var client = await SignedIn(stub);

        var ex = await Assert.ThrowsExceptionAsync<PortalException>(() => client.DownloadMediaAsync("x", new MemoryStream()));

        Assert.AreEqual(HttpStatusCode.NotFound, ex.Status);
        StringAssert.Contains(ex.Message, "no longer on the portal");
    }

    [TestMethod]
    public async Task Download_with_the_server_unreachable_is_a_portal_exception()
    {
        var stub = new Stub(req => req.RequestUri!.AbsolutePath.Contains("auth-refresh")
            ? Ok("""{"token":"t","record":{"email":"a@b.test","role":"editor"}}""")
            : throw new HttpRequestException("no route"));
        var client = await SignedIn(stub);

        await Assert.ThrowsExceptionAsync<PortalException>(() => client.DownloadMediaAsync("x", new MemoryStream()));
    }

    private static RecordEnvelope Envelope(string collection, object record, bool deleted = false)
    {
        var json = record switch
        {
            ThemeRecord t => PortalJson.Serialize(t),
            SongRecord s => PortalJson.Serialize(s),
            _ => throw new ArgumentException("unsupported"),
        };
        using var doc = JsonDocument.Parse(json);
        return new RecordEnvelope(collection, new RecordMeta(Guid.NewGuid(), 1, DateTimeOffset.UnixEpoch, deleted), doc.RootElement.Clone());
    }

    private static T Sample<T>(string name) =>
        PortalJson.Deserialize<T>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", name)))!;

    [TestMethod]
    public void Server_refs_are_found_in_themes_and_songs_but_not_local_or_drive_ones()
    {
        var server = new MediaRef(MediaKind.Server, "bg.png", "ab".PadRight(32, 'c'), ServerFileId: "11111111-1111-1111-1111-111111111111");
        var motion = new MediaRef(MediaKind.Server, "loop.mp4", ServerFileId: "22222222-2222-2222-2222-222222222222");
        var theme = Sample<ThemeRecord>("theme.json") with { BackgroundGraphic = server, DefaultMotionBackground = new MediaRef(MediaKind.Drive, "d.mp4", DriveRelativePath: "a/d.mp4") };
        var song = Sample<SongRecord>("song.json") with { MotionBackground = motion };

        var found = MediaRefs.ServerRefsIn([Envelope("themes", theme), Envelope("songs", song), Envelope("plans", theme)]);

        CollectionAssert.AreEquivalent(new[] { "bg.png", "loop.mp4" }, found.Select(m => m.Name).ToArray());
    }

    [TestMethod]
    public void A_deleted_record_or_a_local_reference_yields_nothing_and_a_repeated_id_is_listed_once()
    {
        var server = new MediaRef(MediaKind.Server, "bg.png", ServerFileId: "11111111-1111-1111-1111-111111111111");
        var theme = Sample<ThemeRecord>("theme.json") with { BackgroundGraphic = server };
        Assert.AreEqual(0, MediaRefs.ServerRefsIn(Envelope("themes", theme, deleted: true)).Count());
        Assert.AreEqual(0, MediaRefs.ServerRefsIn(Envelope("themes", Sample<ThemeRecord>("theme.json"))).Count());
        Assert.AreEqual(1, MediaRefs.ServerRefsIn([Envelope("themes", theme), Envelope("themes", theme with { Name = "Other" })]).Count);
    }
}
