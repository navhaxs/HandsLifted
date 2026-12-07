using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace HandsLiftedApp.Portal;

/// <summary>A signed-in portal user. <see cref="Token"/> is the PocketBase auth token (kept by the caller to resume later).</summary>
public sealed record PortalSession(string Token, string Email, string Role)
{
    public bool CanEditLibrary => Role is "admin" or "editor";
}

public sealed class PortalException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>
/// Desktop/headless client for the portal backend (<c>HandsLiftedApp.Server</c>): sign in, pull and push, as the web page does in
/// <c>portal-client.js</c>. UI-free; the caller owns the <see cref="HttpClient"/> and decides where the token is kept.
/// </summary>
public sealed class PortalClient
{
    private readonly HttpClient _http;
    private readonly Uri _baseUri;

    public PortalSession? Session { get; private set; }

    public PortalClient(HttpClient http, Uri baseUri)
    {
        _http = http;
        _baseUri = baseUri.AbsoluteUri.EndsWith('/') ? baseUri : new Uri(baseUri.AbsoluteUri + "/");
    }

    /// <summary>Resumes a session from a token kept earlier; false (and no session) when the server no longer accepts it.</summary>
    public async Task<bool> ResumeAsync(string token, CancellationToken ct = default)
    {
        Session = new PortalSession(token, "", "");
        try
        {
            await AuthAsync("api/collections/users/auth-refresh", null, ct);
            return true;
        }
        catch (PortalException e) when (e.Status is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden)
        {
            Session = null;
            return false;
        }
    }

    public Task<PortalSession> SignInAsync(string email, string password, CancellationToken ct = default) =>
        AuthAsync("api/collections/users/auth-with-password", Json(("identity", email), ("password", password)), ct);

    public void SignOut() => Session = null;

    // hand-written so the library stays free of reflection-based serialisation (it also builds into the trimmed web core)
    private static StringContent Json(params (string Key, string Value)[] fields)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var (key, value) in fields) writer.WriteString(key, value);
            writer.WriteEndObject();
        }
        return new StringContent(Encoding.UTF8.GetString(stream.ToArray()), Encoding.UTF8, "application/json");
    }

    private async Task<PortalSession> AuthAsync(string path, HttpContent? body, CancellationToken ct)
    {
        using var doc = await SendAsync(HttpMethod.Post, path, body, ct);
        var root = doc.RootElement;
        var record = root.GetProperty("record");
        var role = record.TryGetProperty("role", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString()! : "";
        Session = new PortalSession(root.GetProperty("token").GetString()!, record.GetProperty("email").GetString()!, role);
        return Session;
    }

    /// <summary>Everything changed since <paramref name="since"/> (null = everything) in the named collections (null = all).</summary>
    public async Task<PullResponse> PullAsync(DateTimeOffset? since = null, IEnumerable<string>? collections = null, CancellationToken ct = default)
    {
        var query = new List<string>();
        if (collections != null) query.Add("collections=" + Uri.EscapeDataString(string.Join(',', collections)));
        if (since != null) query.Add("since=" + Uri.EscapeDataString(since.Value.UtcDateTime.ToString("O")));
        var path = "api/portal/pull" + (query.Count > 0 ? "?" + string.Join('&', query) : "");
        var json = await SendRawAsync(HttpMethod.Get, path, null, ct);
        return PortalJson.Deserialize<PullResponse>(json) ?? throw new PortalException("The server sent an empty pull response.");
    }

    /// <summary>Pushes records, each carrying the version the client last saw (0 = new). Results come back per record.</summary>
    public async Task<PushResult> PushAsync(IReadOnlyList<RecordEnvelope> records, CancellationToken ct = default)
    {
        var body = new StringContent(PortalJson.Serialize(new PushRequest(records)), Encoding.UTF8, "application/json");
        var json = await SendRawAsync(HttpMethod.Post, "api/portal/push", body, ct);
        return PortalJson.Deserialize<PushResult>(json) ?? throw new PortalException("The server sent an empty push response.");
    }

    /// <summary>
    /// Streams a media file (<c>MediaRef.ServerFileId</c>) into <paramref name="destination"/>; <paramref name="progress"/> gets 0..1
    /// when the server states the length. The caller verifies the checksum (the server does not recompute it).
    /// </summary>
    public async Task DownloadMediaAsync(string mediaId, Stream destination, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_baseUri, "api/portal/media/" + Uri.EscapeDataString(mediaId)));
        if (Session is { Token.Length: > 0 }) request.Headers.Authorization = new AuthenticationHeaderValue(Session.Token);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (HttpRequestException e)
        {
            throw new PortalException($"Cannot reach the portal server ({e.Message}).");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.Unauthorized) Session = null;
                var text = await response.Content.ReadAsStringAsync(ct);
                throw new PortalException(
                    response.StatusCode == HttpStatusCode.NotFound ? "That file is no longer on the portal." : ErrorMessage(text) ?? $"HTTP {(int)response.StatusCode}",
                    response.StatusCode);
            }

            var length = response.Content.Headers.ContentLength;
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (length is > 0) progress?.Report(Math.Min(1.0, (double)done / length.Value));
            }
            progress?.Report(1);
        }
    }

    private async Task<JsonDocument> SendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct) =>
        JsonDocument.Parse(await SendRawAsync(method, path, content, ct));

    private async Task<string> SendRawAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri(_baseUri, path)) { Content = content };
        if (Session is { Token.Length: > 0 }) request.Headers.Authorization = new AuthenticationHeaderValue(Session.Token);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, ct);
        }
        catch (HttpRequestException e)
        {
            throw new PortalException($"Cannot reach the portal server ({e.Message}).");
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode) return text;
            if (response.StatusCode == HttpStatusCode.Unauthorized) Session = null;
            throw new PortalException(ErrorMessage(text) ?? $"HTTP {(int)response.StatusCode}", response.StatusCode);
        }
    }

    private static string? ErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
