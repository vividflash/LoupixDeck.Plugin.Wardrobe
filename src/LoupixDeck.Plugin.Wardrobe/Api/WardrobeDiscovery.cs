using System.Diagnostics;
using System.Text.Json;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Wardrobe.Api;

/// <summary>Where Wardrobe's Control API answers. <see cref="Api"/> and <see cref="AppVersion"/> come from the ping.</summary>
internal sealed record ApiEndpoint(string BaseUrl, string? Key, bool FromFile, int Api = 1, string? AppVersion = null)
{
    internal Uri BaseUri => new(BaseUrl);

    /// <summary><c>ws://host:port/v1/events</c>.</summary>
    internal Uri EventsUri =>
        new((BaseUrl.StartsWith("https:", StringComparison.OrdinalIgnoreCase) ? "wss" + BaseUrl[5..]
            : BaseUrl.StartsWith("http:", StringComparison.OrdinalIgnoreCase) ? "ws" + BaseUrl[4..]
            : BaseUrl) + "events");
}

/// <summary>
/// Finds Wardrobe: <c>%APPDATA%\Wardrobe\api.json</c> first, else a ping on the plugin's <c>port</c> setting
/// (key from the <c>key</c> setting). Every hit is pinged before it is returned.
/// </summary>
internal sealed class WardrobeDiscovery
{
    internal const string PortKey = "port";
    internal const string KeyKey = "key";
    internal const long DefaultPort = 47110;

    private static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(3);

    private readonly IPluginSettings _settings;
    private readonly HttpClient _http;
    private readonly string _apiJsonPath;
    private readonly Func<int, bool> _isProcessAlive;

    internal WardrobeDiscovery(IPluginSettings settings, HttpClient http, string? apiJsonPath = null,
        Func<int, bool>? isProcessAlive = null)
    {
        _settings = settings;
        _http = http;
        _apiJsonPath = apiJsonPath ?? DefaultApiJsonPath;
        _isProcessAlive = isProcessAlive ?? IsProcessAlive;
    }

    internal static string DefaultApiJsonPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Wardrobe", "api.json");

    internal async Task<ApiEndpoint?> Find(CancellationToken ct)
    {
        var file = ReadFile();
        if (file is not null)
        {
            var filePing = await PingAsync(file.BaseUrl, ct).ConfigureAwait(false);
            if (filePing is not null)
                return file with { Api = filePing.Value.Api, AppVersion = filePing.Value.AppVersion ?? file.AppVersion };
        }

        var baseUrl = $"http://127.0.0.1:{ReadPort(_settings)}/v1/";
        var ping = await PingAsync(baseUrl, ct).ConfigureAwait(false);
        if (ping is null) return null;
        return new ApiEndpoint(baseUrl, ReadKey(_settings), false, ping.Value.Api, ping.Value.AppVersion);
    }

    /// <summary>The file's endpoint, or null when missing, unreadable, incomplete or stale (pid not running).</summary>
    internal ApiEndpoint? ReadFile()
    {
        try
        {
            if (!File.Exists(_apiJsonPath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(_apiJsonPath));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            var api = JsonRead.Long(root, "api");
            var key = JsonRead.Str(root, "key");
            if (api is null || string.IsNullOrEmpty(key)) return null;

            var baseUrl = JsonRead.Str(root, "baseUrl");
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                var port = JsonRead.Long(root, "port");
                if (port is not (> 0 and <= 65535)) return null;
                baseUrl = $"http://127.0.0.1:{port}/v1/";
            }
            if (!baseUrl.EndsWith('/')) baseUrl += "/";
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out _)) return null;

            var pid = JsonRead.Long(root, "pid");
            if (pid is not null && (pid is <= 0 or > int.MaxValue || !_isProcessAlive((int)pid))) return null;

            return new ApiEndpoint(baseUrl, key, true, (int)api, JsonRead.Str(root, "appVersion"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary><c>GET {baseUrl}ping</c>; null unless it answers <c>{"ok":true,"app":"Wardrobe"}</c>.</summary>
    private async Task<(int Api, string? AppVersion)?> PingAsync(string baseUrl, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(PingTimeout);
        try
        {
            using var response = await _http.GetAsync(new Uri(new Uri(baseUrl), "ping"), timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var body = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (!JsonRead.Bool(root, "ok") || JsonRead.Str(root, "app") != "Wardrobe") return null;
            return (JsonRead.Int(root, "api", 0), JsonRead.Str(root, "appVersion"));
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    internal static long ReadPort(IPluginSettings settings)
    {
        var port = ReadNumber(settings.Get<object>(PortKey)) ?? DefaultPort;
        return port is > 0 and <= 65535 ? port : DefaultPort;
    }

    /// <summary>The <c>key</c> setting, trimmed; null when empty.</summary>
    internal static string? ReadKey(IPluginSettings settings)
    {
        var key = settings.Get<object>(KeyKey) switch
        {
            string s => s,
            JsonElement { ValueKind: JsonValueKind.String } e => e.GetString(),
            _ => null,
        };
        key = key?.Trim();
        return string.IsNullOrEmpty(key) ? null : key;
    }

    private static long? ReadNumber(object? value) => value switch
    {
        long l => l,
        int i => i,
        double d when d == Math.Floor(d) => (long)d,
        decimal m when m == Math.Floor(m) => (long)m,
        string s when long.TryParse(s.Trim(), out var p) => p,
        JsonElement { ValueKind: JsonValueKind.Number } e when e.TryGetInt64(out var j) => j,
        JsonElement { ValueKind: JsonValueKind.String } e when long.TryParse(e.GetString(), out var k) => k,
        _ => null,
    };

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch
        {
            return false;
        }
    }
}
