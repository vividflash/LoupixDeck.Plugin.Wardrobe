using System.Text.Json;
using System.Threading.Channels;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Wardrobe.Api;

/// <summary>Test seams; the defaults are the real ones.</summary>
internal sealed record WardrobeServiceOptions
{
    /// <summary>Path of <c>api.json</c>; null = <c>%APPDATA%\Wardrobe\api.json</c>.</summary>
    public string? ApiJsonPath { get; init; }

    /// <summary>pid check for <c>api.json</c>; null = a real process lookup.</summary>
    public Func<int, bool>? IsProcessAlive { get; init; }

    /// <summary>Wait between connection attempts.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// Keeps one connection to Wardrobe's Control API in a background loop (discover, connect the event socket, load
/// the lists, apply events) and exposes the current <see cref="Snapshot"/>. Each attempt re-runs discovery.
/// </summary>
internal sealed class WardrobeService : IDisposable
{
    internal const int IconSize = 144;

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    private readonly IPluginHost _host;
    private readonly WardrobeServiceOptions _options;
    private readonly HttpClient _pingHttp = new() { Timeout = TimeSpan.FromSeconds(5) };
    private readonly WardrobeDiscovery _discovery;
    private readonly object _lock = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<string, byte[]?> _icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _iconsPending = new(StringComparer.OrdinalIgnoreCase);

    private volatile WardrobeSnapshot _snapshot = WardrobeSnapshot.Empty;
    private Session? _session;
    private int _iconGeneration;
    private WardrobeStatus? _loggedStatus;
    private Task _loop = Task.CompletedTask;
    private bool _started;
    private bool _disposed;

    internal WardrobeService(IPluginHost host, WardrobeServiceOptions? options = null)
    {
        _host = host;
        _options = options ?? new WardrobeServiceOptions();
        _discovery = new WardrobeDiscovery(host.Settings, _pingHttp, _options.ApiJsonPath, _options.IsProcessAlive);
    }

    /// <summary>The current immutable snapshot; safe to read from any thread without locking.</summary>
    internal WardrobeSnapshot Snapshot => _snapshot;

    internal WardrobeStatus Status => _snapshot.Status;

    /// <summary>Endpoint of the current connection, null while not connected.</summary>
    internal ApiEndpoint? Endpoint
    {
        get { lock (_lock) return _session?.Endpoint; }
    }

    /// <summary>Raised after a real change of the snapshot or the icon cache, never while a lock is held.</summary>
    internal event Action<ChangeKind>? Changed;

    internal void Start()
    {
        lock (_lock)
        {
            if (_started || _disposed) return;
            _started = true;
        }
        var ct = _cts.Token;
        _loop = Task.Run(() => LoopAsync(ct));
    }

    /// <summary>Drops the current connection; the loop rediscovers (changed settings, new key).</summary>
    internal void Reconnect()
    {
        Session? session;
        lock (_lock) session = _session;
        try
        {
            session?.Cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Session already over.
        }
    }

    /// <summary>
    /// Runs an action (GET, <c>wait=true</c>). A returned <c>state</c> (outfit) is merged at once. Not connected
    /// gives <c>unreachable</c>; a 401 also triggers a reconnect.
    /// </summary>
    internal async Task<ActionResult> RunActionAsync(string path, IReadOnlyDictionary<string, string>? query = null,
        CancellationToken ct = default)
    {
        var session = CurrentSession();
        if (session is null) return ActionResult.Fail(0, ActionResult.Unreachable, "Wardrobe is not connected.");
        var result = await session.Client.ActionAsync(path, query, ct).ConfigureAwait(false);
        return AfterAction(session, result);
    }

    /// <summary>A POST action with a JSON body (preset save); same handling as <see cref="RunActionAsync"/>.</summary>
    internal async Task<ActionResult> RunPostAsync(string path, object body, CancellationToken ct = default)
    {
        var session = CurrentSession();
        if (session is null) return ActionResult.Fail(0, ActionResult.Unreachable, "Wardrobe is not connected.");
        var result = await session.Client.PostJsonAsync(path, body, ct).ConfigureAwait(false);
        return AfterAction(session, result);
    }

    /// <summary>Cached item icon (null bytes = the item has none). A miss starts one background fetch and returns false.</summary>
    internal bool TryGetItemIcon(string file, out byte[]? png) =>
        TryGetIcon("item:" + file, WardrobeClient.PathOf("items", file, "icon"), out png);

    /// <summary>Cached model icon, like <see cref="TryGetItemIcon"/>.</summary>
    internal bool TryGetModelIcon(string id, out byte[]? png) =>
        TryGetIcon("model:" + id, WardrobeClient.PathOf("models", id, "icon"), out png);

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _cts.Cancel();
        try
        {
            _loop.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // The loop ends through cancellation.
        }
        _pingHttp.Dispose();
    }

    private Session? CurrentSession()
    {
        lock (_lock) return _session is not null && _snapshot.IsConnected ? _session : null;
    }

    private ActionResult AfterAction(Session session, ActionResult result)
    {
        if (result.Ok && result.State is { } state)
            Update(session, s => s with { Outfit = Outfit.Parse(state) });
        if (result.Status == 401) Reconnect();
        return result;
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RunSessionAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _host.Logger.Error("Wardrobe: connection loop failed", ex);
            }

            try
            {
                await Task.Delay(_options.RetryDelay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
        SetDisconnected(WardrobeStatus.NotRunning, log: false);
    }

    /// <summary>One attempt, from discovery to disconnect.</summary>
    private async Task RunSessionAsync(CancellationToken ct)
    {
        var endpoint = await _discovery.Find(ct).ConfigureAwait(false);
        if (endpoint is null)
        {
            SetDisconnected(WardrobeStatus.NotRunning);
            return;
        }
        if (endpoint.Api != 1)
        {
            SetDisconnected(WardrobeStatus.Incompatible);
            return;
        }
        if (string.IsNullOrEmpty(endpoint.Key))
        {
            SetDisconnected(WardrobeStatus.NoKey);
            return;
        }

        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var client = new WardrobeClient(endpoint);
        var events = new WardrobeEvents();
        var channel = Channel.CreateUnbounded<(string Type, JsonElement Data)>(new UnboundedChannelOptions { SingleReader = true });
        events.EventReceived += (type, data) => channel.Writer.TryWrite((type, data));
        events.Disconnected += _ => channel.Writer.TryComplete();
        var session = new Session(endpoint, client, sessionCts);
        lock (_lock) _session = session;

        var endStatus = WardrobeStatus.NotRunning;
        try
        {
            using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token))
            {
                connectCts.CancelAfter(ConnectTimeout);
                await events.ConnectAsync(endpoint.EventsUri, endpoint.Key, connectCts.Token).ConfigureAwait(false);
            }

            var appVersion = endpoint.AppVersion;
            var loaded = false;
            await foreach (var (type, data) in channel.Reader.ReadAllAsync(sessionCts.Token).ConfigureAwait(false))
            {
                if (loaded)
                {
                    await HandleEventAsync(session, type, data, sessionCts.Token).ConfigureAwait(false);
                    continue;
                }
                if (type == "hello")
                {
                    appVersion = JsonRead.Str(data, "appVersion") ?? appVersion;
                }
                else if (type == "state")
                {
                    var items = await ReadListAsync(client, "items", Item.Parse, sessionCts.Token).ConfigureAwait(false);
                    var categories = await ReadListAsync(client, "categories", Category.Parse, sessionCts.Token).ConfigureAwait(false);
                    var presets = await ReadListAsync(client, "presets", Preset.Parse, sessionCts.Token).ConfigureAwait(false);
                    var models = await ReadListAsync(client, "models", Model.Parse, sessionCts.Token).ConfigureAwait(false);
                    var expressions = await ReadListAsync(client, "expressions", Expression.Parse, sessionCts.Token).ConfigureAwait(false);
                    var version = appVersion;
                    Update(session, s => s.WithState(data) with
                    {
                        Status = WardrobeStatus.Connected,
                        AppVersion = version,
                        Items = items,
                        Categories = categories,
                        Presets = presets,
                        Models = models,
                        Expressions = expressions,
                    });
                    LogStatus(WardrobeStatus.Connected, $"Wardrobe: connected to Wardrobe {version} on {endpoint.BaseUrl}");
                    loaded = true;
                }
            }
        }
        catch (WardrobeApiException ex) when (ex.Status == 401)
        {
            endStatus = WardrobeStatus.Unauthorized;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Reconnect() or a connect timeout.
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is WardrobeApiException or JsonException or IOException)
        {
            // Unreachable, or a read failed: retry.
        }
        finally
        {
            lock (_lock)
            {
                if (ReferenceEquals(_session, session)) _session = null;
            }
            await events.DisposeAsync().ConfigureAwait(false);
            if (!ct.IsCancellationRequested) SetDisconnected(endStatus);
        }
    }

    private async Task HandleEventAsync(Session session, string type, JsonElement data, CancellationToken ct)
    {
        switch (type)
        {
            case "state":
                Update(session, s => s.WithState(data));
                await ReloadModelsAsync(session, ct).ConfigureAwait(false);
                break;
            case "outfit":
                Update(session, s => s with { Outfit = Outfit.Parse(data) });
                break;
            case "connection":
                Update(session, s => s with { Connection = Connection.Parse(data) });
                break;
            case "head":
                Update(session, s => s.WithHead(data));
                await ReloadModelsAsync(session, ct).ConfigureAwait(false);
                break;
            case "queue":
                Update(session, s => s with { Queue = Queue.Parse(data) });
                break;
            case "undo":
                Update(session, s => s with { Undo = Undo.Parse(data) });
                break;
            case "settings":
                Update(session, s => s with { Settings = WardrobeSnapshot.ParseSettings(data) });
                break;
            case "presets":
                Update(session, s => s with { Presets = JsonRead.List(data, Preset.Parse) });
                break;
            case "expressions":
                Update(session, s => s with { Expressions = JsonRead.List(data, Expression.Parse) });
                break;
            case "catalog":
            {
                var items = await ReadListAsync(session.Client, "items", Item.Parse, ct).ConfigureAwait(false);
                var categories = await ReadListAsync(session.Client, "categories", Category.Parse, ct).ConfigureAwait(false);
                var dropped = DropIcons(session, "item:");
                Update(session, s => s with { Items = items, Categories = categories }, dropped ? ChangeKind.Icons : ChangeKind.None);
                break;
            }
            case "action":
                if (JsonRead.Str(data, "phase") == "failed")
                {
                    var error = JsonRead.Prop(data, "error");
                    _host.Logger.Info($"Wardrobe: action {JsonRead.Str(data, "label")} failed: {JsonRead.Str(error, "code")} " +
                                      (JsonRead.Str(error, "message") ?? JsonRead.Str(data, "message")));
                }
                break;
        }
    }

    private async Task ReloadModelsAsync(Session session, CancellationToken ct)
    {
        var models = await ReadListAsync(session.Client, "models", Model.Parse, ct).ConfigureAwait(false);
        Update(session, s => s with { Models = models });
    }

    private static async Task<IReadOnlyList<T>> ReadListAsync<T>(WardrobeClient client, string path,
        Func<JsonElement, T?> parse, CancellationToken ct) where T : class =>
        JsonRead.List(await client.GetDataAsync(path, ct).ConfigureAwait(false), parse);

    private bool TryGetIcon(string key, string path, out byte[]? png)
    {
        Session? session;
        int generation;
        lock (_lock)
        {
            if (_icons.TryGetValue(key, out png)) return true;
            session = _session;
            if (session is null || !_snapshot.IsConnected || !_iconsPending.Add(key)) return false;
            generation = _iconGeneration;
        }
        _ = FetchIconAsync(session, key, path, generation);
        return false;
    }

    private async Task FetchIconAsync(Session session, string key, string path, int generation)
    {
        byte[]? png = null;
        var ok = false;
        try
        {
            png = await session.Client.GetIconAsync(path, IconSize, session.Cts.Token).ConfigureAwait(false);
            ok = true;
        }
        catch (Exception ex) when (ex is WardrobeApiException or OperationCanceledException or ObjectDisposedException)
        {
            // Not cached: the next render asks again.
        }

        lock (_lock)
        {
            _iconsPending.Remove(key);
            if (!ok || generation != _iconGeneration || !ReferenceEquals(_session, session)) return;
            _icons[key] = png;
        }
        Raise(ChangeKind.Icons);
    }

    /// <summary>Drops cached icons whose key starts with <paramref name="prefix"/> (null = all). True when any were cached.</summary>
    private bool DropIcons(Session? session, string? prefix)
    {
        lock (_lock)
        {
            if (session is not null && !ReferenceEquals(_session, session)) return false;
            _iconGeneration++;
            var keys = _icons.Keys.Where(k => prefix is null || k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var k in keys) _icons.Remove(k);
            return keys.Count > 0;
        }
    }

    /// <summary>Applies <paramref name="change"/> unless <paramref name="session"/> is no longer current; raises the diff.</summary>
    private void Update(Session? session, Func<WardrobeSnapshot, WardrobeSnapshot> change, ChangeKind extra = ChangeKind.None)
    {
        ChangeKind kinds;
        lock (_lock)
        {
            if (session is not null && !ReferenceEquals(_session, session)) return;
            var old = _snapshot;
            var next = change(old);
            kinds = WardrobeSnapshot.Diff(old, next) | extra;
            _snapshot = next;
        }
        Raise(kinds);
    }

    private void SetDisconnected(WardrobeStatus status, bool log = true)
    {
        var dropped = DropIcons(null, null);
        Update(null, _ => WardrobeSnapshot.Empty with { Status = status }, dropped ? ChangeKind.Icons : ChangeKind.None);
        if (!log) return;
        switch (status)
        {
            case WardrobeStatus.NotRunning:
                LogStatus(status, "Wardrobe: not running or its API access is off, retrying");
                break;
            case WardrobeStatus.NoKey:
                LogStatus(status, "Wardrobe: no key (api.json missing and the key setting is empty)", warn: true);
                break;
            case WardrobeStatus.Unauthorized:
                LogStatus(status, "Wardrobe: the key was refused", warn: true);
                break;
            case WardrobeStatus.Incompatible:
                LogStatus(status, "Wardrobe: incompatible API access version", warn: true);
                break;
        }
    }

    /// <summary>Logs only when the status differs from the last logged one.</summary>
    private void LogStatus(WardrobeStatus status, string message, bool warn = false)
    {
        lock (_lock)
        {
            if (_loggedStatus == status) return;
            _loggedStatus = status;
        }
        if (warn) _host.Logger.Warn(message);
        else _host.Logger.Info(message);
    }

    private void Raise(ChangeKind kinds)
    {
        if (kinds == ChangeKind.None) return;
        try
        {
            Changed?.Invoke(kinds);
        }
        catch (Exception ex)
        {
            _host.Logger.Error("Wardrobe: change handler failed", ex);
        }
    }

    private sealed record Session(ApiEndpoint Endpoint, WardrobeClient Client, CancellationTokenSource Cts);
}
