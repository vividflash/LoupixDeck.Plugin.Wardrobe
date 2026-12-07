using System.Net;
using System.Text;
using System.Text.Json;

namespace LoupixDeck.Plugin.Wardrobe.Api;

/// <summary>Answer to an action request.</summary>
internal sealed record ActionResult(
    bool Ok,
    bool Done,
    int Status,
    long? ActionId,
    string? Mode,
    string? Message,
    string? ErrorCode,
    string? ErrorMessage,
    JsonElement? State)
{
    internal const string Unreachable = "unreachable";

    internal static ActionResult Fail(int status, string code, string message) =>
        new(false, false, status, null, null, null, code, message, null);
}

/// <summary>A read failed: HTTP status (0 = transport) and the contract's error code.</summary>
internal sealed class WardrobeApiException(int status, string code, string message) : Exception(message)
{
    internal int Status { get; } = status;
    internal string Code { get; } = code;
}

/// <summary>HTTP side of the Control API. Paths are relative to <c>/v1/</c>; build them with <see cref="PathOf"/>.</summary>
internal sealed class WardrobeClient : IDisposable
{
    internal const string KeyHeader = "X-Wardrobe-Key";
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly HttpClient _http;
    private readonly Uri _base;

    internal WardrobeClient(ApiEndpoint endpoint, HttpMessageHandler? handler = null)
    {
        _base = endpoint.BaseUri;
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = Timeout;
        if (!string.IsNullOrEmpty(endpoint.Key)) _http.DefaultRequestHeaders.Add(KeyHeader, endpoint.Key);
    }

    /// <summary>Joins segments with <c>/</c>, each one percent-encoded (<c>%20</c> for a space, <c>%25</c> for <c>%</c>).</summary>
    internal static string PathOf(params string[] segments) => string.Join('/', segments.Select(Uri.EscapeDataString));

    /// <summary>A read: returns <c>data</c> of <c>{ok, mode, data}</c>.</summary>
    internal async Task<JsonElement> GetDataAsync(string path, CancellationToken ct = default)
    {
        var (status, body) = await SendAsync(HttpMethod.Get, BuildUri(path, null, false), null, ct).ConfigureAwait(false);
        JsonElement root = ParseObject(body)
                   ?? throw new WardrobeApiException(status, ActionResult.Unreachable, "Answer is not JSON.");
        if (status is < 200 or > 299 || !JsonRead.Bool(root, "ok"))
        {
            var error = JsonRead.Prop(root, "error");
            throw new WardrobeApiException(status, JsonRead.Str(error, "code") ?? "error",
                JsonRead.Str(error, "message") ?? $"HTTP {status}");
        }
        return JsonRead.Prop(root, "data");
    }

    /// <summary>An action as GET (<c>wait=true</c> unless the query sets it).</summary>
    internal async Task<ActionResult> ActionAsync(string path, IReadOnlyDictionary<string, string>? query = null,
        CancellationToken ct = default)
    {
        try
        {
            var (status, body) = await SendAsync(HttpMethod.Get, BuildUri(path, query, true), null, ct).ConfigureAwait(false);
            return ParseAction(status, body);
        }
        catch (WardrobeApiException ex)
        {
            return ActionResult.Fail(ex.Status, ex.Code, ex.Message);
        }
    }

    /// <summary>A POST with a JSON body (preset save).</summary>
    internal async Task<ActionResult> PostJsonAsync(string path, object body, CancellationToken ct = default)
    {
        try
        {
            var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            var (status, answer) = await SendAsync(HttpMethod.Post, BuildUri(path, null, false), content, ct).ConfigureAwait(false);
            return ParseAction(status, answer);
        }
        catch (WardrobeApiException ex)
        {
            return ActionResult.Fail(ex.Status, ex.Code, ex.Message);
        }
    }

    /// <summary>PNG bytes; null on 404 (no icon).</summary>
    internal async Task<byte[]?> GetIconAsync(string path, int size, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string> { ["size"] = size.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        var (status, body) = await SendAsync(HttpMethod.Get, BuildUri(path, query, false), null, ct).ConfigureAwait(false);
        if (status == (int)HttpStatusCode.NotFound) return null;
        if (status is < 200 or > 299)
        {
            var error = JsonRead.Prop(ParseObject(body) ?? default, "error");
            throw new WardrobeApiException(status, JsonRead.Str(error, "code") ?? "error", JsonRead.Str(error, "message") ?? $"HTTP {status}");
        }
        return body;
    }

    public void Dispose() => _http.Dispose();

    internal Uri BuildUri(string path, IReadOnlyDictionary<string, string>? query, bool addWait)
    {
        var rel = path.TrimStart('/');
        if (rel.StartsWith("v1/", StringComparison.OrdinalIgnoreCase)) rel = rel[3..];

        var parts = new List<string>();
        if (query is not null)
            parts.AddRange(query.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
        if (addWait && (query is null || !query.Keys.Any(k => k.Equals("wait", StringComparison.OrdinalIgnoreCase))))
            parts.Add("wait=true");
        if (parts.Count > 0) rel += (rel.Contains('?') ? "&" : "?") + string.Join('&', parts);
        return new Uri(_base, rel);
    }

    private async Task<(int Status, byte[] Body)> SendAsync(HttpMethod method, Uri uri, HttpContent? content,
        CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, uri) { Content = content };
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            return ((int)response.StatusCode, body);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested
                                   && ex is HttpRequestException or TaskCanceledException or IOException
                                       or ObjectDisposedException)
        {
            throw new WardrobeApiException(0, ActionResult.Unreachable, ex.Message);
        }
    }

    private static ActionResult ParseAction(int status, byte[] body)
    {
        var parsed = ParseObject(body);
        if (parsed is not { } root) return ActionResult.Fail(status, ActionResult.Unreachable, "Answer is not JSON.");

        if (JsonRead.Bool(root, "ok") && status is >= 200 and <= 299)
        {
            var done = JsonRead.Prop(root, "done");
            var state = JsonRead.Prop(root, "state");
            return new ActionResult(true,
                done.ValueKind is JsonValueKind.True or JsonValueKind.False ? done.ValueKind == JsonValueKind.True : status != 202,
                status, JsonRead.Long(root, "actionId"), JsonRead.Str(root, "mode"), JsonRead.Str(root, "message"),
                null, null, state.ValueKind == JsonValueKind.Object ? state : null);
        }

        var error = JsonRead.Prop(root, "error");
        return ActionResult.Fail(status, JsonRead.Str(error, "code") ?? "error", JsonRead.Str(error, "message") ?? $"HTTP {status}");
    }

    private static JsonElement? ParseObject(byte[] body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
