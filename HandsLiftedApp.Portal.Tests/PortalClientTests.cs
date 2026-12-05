using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Portal.Tests;

[TestClass]
public class PortalClientTests
{
    private sealed class Stub(Func<HttpRequestMessage, string, (HttpStatusCode, string)> reply) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Seen { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            Seen.Add((request, body));
            var (status, json) = reply(request, body);
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static PortalClient Client(Stub stub) => new(new HttpClient(stub), new Uri("http://server.test:8090"));

    private const string AuthJson = """{"token":"tok-1","record":{"email":"dev@example.test","role":"editor"}}""";

    [TestMethod]
    public async Task Sign_in_posts_the_credentials_and_keeps_the_token_and_role()
    {
        var stub = new Stub((_, _) => (HttpStatusCode.OK, AuthJson));
        var client = Client(stub);

        var session = await client.SignInAsync("dev@example.test", "pa\"ss");

        Assert.AreEqual("tok-1", session.Token);
        Assert.AreEqual("editor", session.Role);
        Assert.IsTrue(session.CanEditLibrary);
        Assert.AreEqual("http://server.test:8090/api/collections/users/auth-with-password", stub.Seen[0].Request.RequestUri!.ToString());
        using var sent = JsonDocument.Parse(stub.Seen[0].Body);
        Assert.AreEqual("dev@example.test", sent.RootElement.GetProperty("identity").GetString());
        Assert.AreEqual("pa\"ss", sent.RootElement.GetProperty("password").GetString(), "special characters survive");
    }

    [TestMethod]
    public async Task A_wrong_password_surfaces_the_servers_message()
    {
        var stub = new Stub((_, _) => (HttpStatusCode.BadRequest, """{"message":"Failed to authenticate."}"""));

        var ex = await Assert.ThrowsExceptionAsync<PortalException>(() => Client(stub).SignInAsync("a@b.test", "nope"));

        Assert.AreEqual("Failed to authenticate.", ex.Message);
        Assert.AreEqual(HttpStatusCode.BadRequest, ex.Status);
    }

    [TestMethod]
    public async Task Pull_sends_the_token_collections_and_since_and_parses_the_records()
    {
        var stub = new Stub((req, _) => req.RequestUri!.AbsolutePath.EndsWith("auth-with-password")
            ? (HttpStatusCode.OK, AuthJson)
            : (HttpStatusCode.OK, """{"serverTime":"2026-12-06T01:00:00Z","records":[{"collection":"songs","meta":{"id":"11111111-1111-1111-1111-111111111111","version":2,"updatedAt":"2026-12-06T00:00:00Z","deleted":false},"data":{"title":"X"}}],"schemaVersion":1}"""));
        var client = Client(stub);
        await client.SignInAsync("a@b.test", "pw");

        var pull = await client.PullAsync(new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero), new[] { "songs", "plans" });

        var request = stub.Seen[1].Request;
        Assert.AreEqual("tok-1", request.Headers.Authorization!.ToString());
        StringAssert.Contains(request.RequestUri!.Query, "collections=songs%2Cplans");
        StringAssert.Contains(request.RequestUri.Query, "since=2026-12-05T00%3A00%3A00.0000000Z");
        Assert.AreEqual(1, pull.Records.Count);
        Assert.AreEqual(2, pull.Records[0].Meta.Version);
        Assert.AreEqual("songs", pull.Records[0].Collection);
    }

    [TestMethod]
    public async Task Push_posts_the_envelopes_and_reads_per_record_results()
    {
        var id = Guid.NewGuid();
        var stub = new Stub((_, _) => (HttpStatusCode.OK,
            $$"""{"results":[{"id":"{{id}}","outcome":"Rejected","message":"Server copy is newer"}],"schemaVersion":1}"""));
        var envelope = new RecordEnvelope("songs", new RecordMeta(id, 0, DateTimeOffset.UnixEpoch), JsonDocument.Parse("""{"title":"T"}""").RootElement.Clone());

        var result = await Client(stub).PushAsync(new[] { envelope });

        Assert.AreEqual(PushOutcome.Rejected, result.Results[0].Outcome);
        StringAssert.Contains(stub.Seen[0].Body, id.ToString());
        StringAssert.Contains(stub.Seen[0].Body, "\"collection\":\"songs\"");
    }

    [TestMethod]
    public async Task An_expired_token_clears_the_session_and_resume_reports_false()
    {
        var stub = new Stub((_, _) => (HttpStatusCode.Unauthorized, """{"message":"The request requires valid record authorization token."}"""));
        var client = Client(stub);

        Assert.IsFalse(await client.ResumeAsync("old-token"));
        Assert.IsNull(client.Session);
    }

    // Opt-in: PORTAL_LIVE_URL / PORTAL_LIVE_EMAIL / PORTAL_LIVE_PASSWORD point at a running dev server (tools\server.ps1 start + seed).
    [TestMethod]
    public async Task Live_server_sign_in_and_pull_round_trip()
    {
        var url = Environment.GetEnvironmentVariable("PORTAL_LIVE_URL");
        if (url == null) Assert.Inconclusive("Set PORTAL_LIVE_URL, PORTAL_LIVE_EMAIL and PORTAL_LIVE_PASSWORD to run against a dev server.");
        var client = new PortalClient(new HttpClient(), new Uri(url));

        var session = await client.SignInAsync(Environment.GetEnvironmentVariable("PORTAL_LIVE_EMAIL")!, Environment.GetEnvironmentVariable("PORTAL_LIVE_PASSWORD")!);
        Assert.IsTrue(await new PortalClient(new HttpClient(), new Uri(url)).ResumeAsync(session.Token), "the token resumes a session");
        var pull = await client.PullAsync();

        Assert.IsTrue(pull.Records.Count > 0, "the dev server has seeded records");
        foreach (var e in pull.Records.Where(e => !e.Meta.Deleted))
        {
            _ = e.Collection switch
            {
                "songs" => (object?)PortalJson.Deserialize<SongRecord>(e.Data.GetRawText()),
                "themes" => PortalJson.Deserialize<ThemeRecord>(e.Data.GetRawText()),
                "plans" => PortalJson.Deserialize<PlanRecord>(e.Data.GetRawText()),
                _ => null,
            };
        }
    }

    [TestMethod]
    public async Task An_unreachable_server_is_a_readable_error()
    {
        var client = new PortalClient(new HttpClient(new Stub((_, _) => throw new HttpRequestException("refused"))), new Uri("http://nowhere.test/"));

        var ex = await Assert.ThrowsExceptionAsync<PortalException>(() => client.PullAsync());

        StringAssert.Contains(ex.Message, "Cannot reach the portal server");
    }
}
