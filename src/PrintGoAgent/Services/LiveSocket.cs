using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace PrintGo.Agent.Services;

/// <summary>
/// WebSocket to printgo-backend for instant "job.queued" events.
/// Reconnects with backoff and pings every 4 minutes (API Gateway drops idle sockets after 10).
/// The agent also polls, so a dropped socket only delays printing, never loses orders.
/// </summary>
internal sealed class LiveSocket : IDisposable
{
    private readonly string _url;
    private readonly CancellationTokenSource _cts = new();

    public LiveSocket(string wsUrl, string token)
    {
        _url = $"{wsUrl.TrimEnd('/')}?token={Uri.EscapeDataString(token)}";
    }

    public event Action<string, JsonElement>? Message;
    public event Action<bool>? ConnectionChanged;

    public void Start() => _ = Task.Run(() => RunAsync(_cts.Token));

    private async Task RunAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (!ct.IsCancellationRequested)
        {
            using var ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
            try
            {
                await ws.ConnectAsync(new Uri(_url), ct).ConfigureAwait(false);
                Log.Info("Live connection open");
                ConnectionChanged?.Invoke(true);
                delay = TimeSpan.FromSeconds(1);

                using var pingCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var pinger = PingLoopAsync(ws, pingCts.Token);
                await ReceiveLoopAsync(ws, ct).ConfigureAwait(false);
                pingCts.Cancel();
                try
                {
                    await pinger.ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // ping loop ends with the socket
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Warn($"Live connection error: {ex.Message}");
            }

            ConnectionChanged?.Invoke(false);
            try
            {
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 60));
        }
    }

    private static async Task PingLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var ping = Encoding.UTF8.GetBytes("{\"action\":\"ping\"}");
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            await Task.Delay(TimeSpan.FromMinutes(4), ct).ConfigureAwait(false);
            if (ws.State == WebSocketState.Open)
            {
                await ws.SendAsync(new ArraySegment<byte>(ping), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close) break;
            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage) continue;

            var text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            message.SetLength(0);
            try
            {
                using var doc = JsonDocument.Parse(text);
                var type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : null;
                if (type is null || type == "pong") continue;
                var data = doc.RootElement.TryGetProperty("data", out var d) ? d.Clone() : default;
                Message?.Invoke(type, data);
            }
            catch (JsonException)
            {
                // ignore malformed messages
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
