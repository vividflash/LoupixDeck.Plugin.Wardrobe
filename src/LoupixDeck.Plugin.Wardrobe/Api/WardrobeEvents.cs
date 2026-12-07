using System.Net;
using System.Net.WebSockets;
using System.Text.Json;

namespace LoupixDeck.Plugin.Wardrobe.Api;

/// <summary>
/// The <c>/v1/events</c> WebSocket. Raises <see cref="EventReceived"/> for every <c>{type, data}</c> text message
/// (multi-frame messages reassembled) and <see cref="Disconnected"/> once when the socket closes, fails or goes dead.
/// </summary>
internal sealed class WardrobeEvents : IAsyncDisposable
{
    /// <summary>Wardrobe pings every 30 s; our own ping with a 45 s pong timeout ends a dead socket within 75 s.</summary>
    internal static readonly TimeSpan DefaultKeepAliveInterval = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan DefaultKeepAliveTimeout = TimeSpan.FromSeconds(45);

    private readonly TimeSpan _keepAliveInterval;
    private readonly TimeSpan _keepAliveTimeout;
    private readonly object _lock = new();

    private ClientWebSocket? _socket;
    private CancellationTokenSource? _loopCts;
    private Task _loopTask = Task.CompletedTask;
    private bool _connected;
    private bool _disposed;

    internal WardrobeEvents(TimeSpan? keepAliveInterval = null, TimeSpan? keepAliveTimeout = null)
    {
        _keepAliveInterval = keepAliveInterval ?? DefaultKeepAliveInterval;
        _keepAliveTimeout = keepAliveTimeout ?? DefaultKeepAliveTimeout;
    }

    /// <summary>(type, data) of each event; data is a detached clone.</summary>
    internal event Action<string, JsonElement>? EventReceived;

    /// <summary>Raised once per connection; the argument is the close code the server sent (1001 = Wardrobe quit or API off).</summary>
    internal event Action<WebSocketCloseStatus?>? Disconnected;

    /// <summary>Connects; a refused key throws <see cref="WardrobeApiException"/> with status 401.</summary>
    internal async Task ConnectAsync(Uri uri, string? key, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        socket.Options.KeepAliveInterval = _keepAliveInterval;
        socket.Options.KeepAliveTimeout = _keepAliveTimeout;
        if (!string.IsNullOrEmpty(key)) socket.Options.SetRequestHeader(WardrobeClient.KeyHeader, key);
        try
        {
            await socket.ConnectAsync(uri, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            var status = socket.HttpStatusCode;
            socket.Dispose();
            if (status == HttpStatusCode.Unauthorized)
                throw new WardrobeApiException(401, "unauthorized", "Key refused.");
            throw new WardrobeApiException((int)status, ActionResult.Unreachable, ex.Message);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        var cts = new CancellationTokenSource();
        lock (_lock)
        {
            _socket = socket;
            _loopCts = cts;
            _connected = true;
        }
        _loopTask = Task.Run(() => ReceiveLoopAsync(socket, cts.Token));
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        WebSocketCloseStatus? closeStatus = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                message.SetLength(0);
                ValueWebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        closeStatus = socket.CloseStatus;
                        return;
                    }
                    message.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);

                if (result.MessageType != WebSocketMessageType.Text) continue;
                try
                {
                    Dispatch(message.GetBuffer().AsMemory(0, (int)message.Length));
                }
                catch (JsonException)
                {
                    // A bad message must not take the connection down.
                }
            }
        }
        catch
        {
            // Socket failure, dead keep-alive or cancellation: handled below.
        }
        finally
        {
            if (closeStatus is not null)
            {
                try
                {
                    using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, closeCts.Token).ConfigureAwait(false);
                }
                catch
                {
                    // Already gone.
                }
            }
            socket.Abort();
            MarkDisconnected(closeStatus);
        }
    }

    private void Dispatch(ReadOnlyMemory<byte> json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var type = JsonRead.Str(root, "type");
        if (type is null) return;
        var data = JsonRead.Prop(root, "data").Clone();
        try
        {
            EventReceived?.Invoke(type, data);
        }
        catch
        {
            // Subscriber errors stay with the subscriber.
        }
    }

    private void MarkDisconnected(WebSocketCloseStatus? status)
    {
        lock (_lock)
        {
            if (!_connected) return;
            _connected = false;
        }
        try
        {
            Disconnected?.Invoke(status);
        }
        catch
        {
            // Subscriber errors stay with the subscriber.
        }
    }

    public async ValueTask DisposeAsync()
    {
        ClientWebSocket? socket;
        CancellationTokenSource? cts;
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            socket = _socket;
            cts = _loopCts;
        }
        if (socket is { State: WebSocketState.Open })
        {
            try
            {
                using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, closeCts.Token).ConfigureAwait(false);
            }
            catch
            {
                // Closing is best effort.
            }
        }
        try { cts?.Cancel(); } catch (ObjectDisposedException) { }
        socket?.Abort();
        try { await _loopTask.ConfigureAwait(false); } catch { }
        socket?.Dispose();
        cts?.Dispose();
    }
}
