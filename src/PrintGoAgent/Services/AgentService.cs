using System.Text.Json;
using System.Threading.Channels;
using PrintGo.Agent.Printing;

namespace PrintGo.Agent.Services;

internal enum AgentState
{
    Starting,
    Online,
    Offline,
    Paused,
    PlanExpired,
}

/// <summary>
/// Keeps the PC connected to the shop and prints queued orders one at a time, in order.
/// Jobs arrive over the WebSocket ("job.queued") and by polling every minute as a safety net.
/// </summary>
internal sealed class AgentService : IDisposable
{
    private readonly AgentConfig _config;
    private readonly ApiClient _api;
    private readonly Channel<JobView> _queue = Channel.CreateUnbounded<JobView>(new UnboundedChannelOptions { SingleReader = true });
    private readonly HashSet<string> _pending = new();
    private readonly object _gate = new();
    private readonly CancellationTokenSource _cts = new();
    private LiveSocket? _socket;
    private PrinterChoice _printers = PrinterChoice.Empty;
    private string _printerSignature = "";
    private bool _socketUp;
    private bool _planExpired;

    public AgentService(AgentConfig config)
    {
        _config = config;
        _api = new ApiClient(config.ApiUrl);
        _api.SetToken(config.Token);
    }

    public event Action<AgentState, string>? StateChanged;
    public event Action<string, string, bool>? Notify; // title, text, isError
    public event Action? Revoked;

    public AgentState State { get; private set; } = AgentState.Starting;
    public string StatusText { get; private set; } = "Starting…";
    public int PrintedToday { get; private set; }
    private DateOnly _printedDay = DateOnly.FromDateTime(DateTime.Now);

    public void Start()
    {
        var ct = _cts.Token;
        _ = Task.Run(() => BootAsync(ct));
        _ = Task.Run(() => WorkerAsync(ct));
        _ = Task.Run(() => HousekeepingAsync(ct));
    }

    private async Task BootAsync(CancellationToken ct)
    {
        await RefreshConfigAsync(ct).ConfigureAwait(false);
        await ReportPrintersAsync(force: true, ct).ConfigureAwait(false);
        StartSocket();
        await PollAsync(ct).ConfigureAwait(false);
    }

    private void StartSocket()
    {
        var token = _config.Token;
        if (string.IsNullOrEmpty(_config.WsUrl) || token is null) return;
        _socket = new LiveSocket(_config.WsUrl, token);
        _socket.ConnectionChanged += up =>
        {
            _socketUp = up;
            UpdateState();
            if (up) _ = PollAsync(_cts.Token); // catch anything missed while disconnected
        };
        _socket.Message += OnSocketMessage;
        _socket.Start();
    }

    private void OnSocketMessage(string type, JsonElement data)
    {
        try
        {
            switch (type)
            {
                case "job.queued":
                    var job = data.Deserialize<JobView>(ApiClient.Json);
                    if (job is not null) Enqueue(job);
                    break;
                case "printers.updated":
                    _printers = data.Deserialize<PrinterChoice>(ApiClient.Json) ?? _printers;
                    Log.Info("Printer choice updated from shop panel");
                    break;
                case "agent.revoked":
                    if (data.TryGetProperty("agentId", out var id) && id.GetString() == _config.AgentId) HandleRevoked();
                    break;
                case "plan.updated":
                    _ = RefreshConfigAsync(_cts.Token);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Could not handle '{type}'", ex);
        }
    }

    private void Enqueue(JobView job)
    {
        lock (_gate)
        {
            if (!_pending.Add(job.Id)) return;
        }
        _queue.Writer.TryWrite(job);
        Log.Info($"Order {job.Code} queued ({job.TotalPages} pages)");
    }

    // ------------------------------------------------------------------ background loops
    private async Task HousekeepingAsync(CancellationToken ct)
    {
        var tick = 0;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            tick++;
            try
            {
                await _api.HeartbeatAsync(ct).ConfigureAwait(false);
                SetOnline(true);
            }
            catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.Unauthorized)
            {
                HandleRevoked();
                return;
            }
            catch (Exception ex)
            {
                Log.Warn($"Heartbeat failed: {ex.Message}");
                SetOnline(false);
            }
            await PollAsync(ct).ConfigureAwait(false);
            if (tick % 10 == 0)
            {
                await ReportPrintersAsync(force: false, ct).ConfigureAwait(false);
                await RefreshConfigAsync(ct).ConfigureAwait(false);
            }
            CleanTemp();
        }
    }

    private bool _apiUp = true;

    private void SetOnline(bool up)
    {
        if (_apiUp == up) return;
        _apiUp = up;
        UpdateState();
    }

    public async Task PollAsync(CancellationToken ct)
    {
        if (_config.Paused) return;
        try
        {
            var res = await _api.PendingJobsAsync(ct).ConfigureAwait(false);
            foreach (var job in res.Jobs) Enqueue(job);
            SetOnline(true);
        }
        catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.Unauthorized)
        {
            HandleRevoked();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn($"Could not check for orders: {ex.Message}");
            SetOnline(false);
        }
    }

    private async Task RefreshConfigAsync(CancellationToken ct)
    {
        try
        {
            var me = await _api.MeAsync(ct).ConfigureAwait(false);
            _printers = me.Printers ?? PrinterChoice.Empty;
            _planExpired = !me.Plan.Active;
            if (_config.ShopName != me.Shop.Name)
            {
                _config.ShopName = me.Shop.Name;
                _config.Save();
            }
            SetOnline(true);
        }
        catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.Unauthorized)
        {
            HandleRevoked();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn($"Could not load shop settings: {ex.Message}");
            SetOnline(false);
        }
        UpdateState();
    }

    public async Task ReportPrintersAsync(bool force, CancellationToken ct)
    {
        try
        {
            var printers = PrinterCatalog.List();
            var signature = string.Join('|', printers.Select(p => $"{p.Name}:{p.IsDefault}"));
            if (!force && signature == _printerSignature) return;
            await _api.ReportPrintersAsync(printers, ct).ConfigureAwait(false);
            _printerSignature = signature;
            Log.Info($"Reported {printers.Count} printer(s)");
            // the server may have auto-enabled the first printer
            await RefreshConfigAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn($"Could not report printers: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------ printing
    private static string TempRoot => Path.Combine(AppInfo.DataDir, "jobs");

    private async Task WorkerAsync(CancellationToken ct)
    {
        await foreach (var job in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            while (_config.Paused && !ct.IsCancellationRequested)
            {
                await Task.Delay(1000, ct).ConfigureAwait(false);
            }
            try
            {
                await PrintJobAsync(job, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Error($"Order {job.Code} crashed the worker", ex);
            }
            finally
            {
                lock (_gate) _pending.Remove(job.Id);
            }
        }
    }

    private async Task PrintJobAsync(JobView job, CancellationToken ct)
    {
        var needsColor = job.Files?.Any(f => f.Color == "color") ?? false;
        var printer = PrinterCatalog.Pick(_printers, needsColor);

        ClaimResponse claim;
        try
        {
            claim = await _api.ClaimAsync(job.Id, printer, ct).ConfigureAwait(false);
        }
        catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.Conflict)
        {
            Log.Info($"Order {job.Code} skipped: {ex.Message}"); // cancelled, or another PC took it
            return;
        }
        catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.PaymentRequired)
        {
            _planExpired = true;
            UpdateState();
            Notify?.Invoke("PrintGo plan expired", "Renew your plan in the shop panel to keep printing.", true);
            return;
        }

        if (claim.Printers is not null) _printers = claim.Printers;
        var dir = Path.Combine(TempRoot, job.Id);
        Directory.CreateDirectory(dir);
        try
        {
            if (printer is null) throw new InvalidOperationException("No printer found. Install a printer in Windows and choose it in the shop panel.");
            Notify?.Invoke($"Printing {job.Code}", $"{job.CustomerName}: {job.TotalPages} pages on {printer}", false);

            foreach (var file in claim.Files.OrderBy(f => f.Index))
            {
                var ext = file.ContentType switch { "application/pdf" => ".pdf", "image/png" => ".png", _ => ".jpg" };
                var local = Path.Combine(dir, $"{file.Index}{ext}");
                await _api.DownloadAsync(file.DownloadUrl, local, ct).ConfigureAwait(false);
                var filePrinter = PrinterCatalog.Pick(_printers, file.Print.Color == "color") ?? printer;
                await FilePrinter.PrintAsync(local, file.ContentType, file.Print, filePrinter, ct).ConfigureAwait(false);
            }

            await _api.CompleteAsync(job.Id, claim.Job.TotalPages, ct).ConfigureAwait(false);
            CountPrinted();
            Log.Info($"Order {job.Code} printed");
            Notify?.Invoke($"Order {job.Code} printed", $"{job.CustomerName}: {job.TotalPages} pages", false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error($"Order {job.Code} failed", ex);
            var message = ex is ApiException or InvalidOperationException or TimeoutException or FormatException
                ? ex.Message
                : "Printing failed. Check that the printer is on and connected.";
            try
            {
                await _api.FailAsync(job.Id, message, ct).ConfigureAwait(false);
            }
            catch (Exception reportEx)
            {
                Log.Warn($"Could not report failure: {reportEx.Message}");
            }
            Notify?.Invoke($"Order {job.Code} not printed", message, true);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    private void CountPrinted()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (today != _printedDay)
        {
            _printedDay = today;
            PrintedToday = 0;
        }
        PrintedToday++;
        UpdateState();
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not delete {dir}: {ex.Message}");
        }
    }

    private static void CleanTemp()
    {
        try
        {
            if (!Directory.Exists(TempRoot)) return;
            foreach (var d in new DirectoryInfo(TempRoot).GetDirectories())
            {
                if (d.CreationTimeUtc < DateTime.UtcNow.AddHours(-2)) TryDelete(d.FullName);
            }
        }
        catch
        {
            // ignore
        }
    }

    // ------------------------------------------------------------------ state
    public void SetPaused(bool paused)
    {
        _config.Paused = paused;
        _config.Save();
        UpdateState();
        if (!paused) _ = PollAsync(_cts.Token);
    }

    private void UpdateState()
    {
        var (state, text) =
            _config.Paused ? (AgentState.Paused, "Paused: orders wait until you resume")
            : _planExpired ? (AgentState.PlanExpired, "Plan expired: renew in the shop panel")
            : !_apiUp ? (AgentState.Offline, "Offline: orders will print when the internet is back")
            : (AgentState.Online, _socketUp ? "Online: ready to print" : "Online (checking every minute)");
        if (state == State && text == StatusText) return;
        State = state;
        StatusText = text;
        StateChanged?.Invoke(state, text);
    }

    private int _revoked;

    private void HandleRevoked()
    {
        if (Interlocked.Exchange(ref _revoked, 1) == 1) return;
        Log.Warn("This PC was disconnected from the shop");
        Revoked?.Invoke();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _socket?.Dispose();
        _api.Dispose();
        _cts.Dispose();
    }
}
