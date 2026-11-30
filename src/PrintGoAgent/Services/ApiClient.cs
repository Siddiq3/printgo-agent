using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace PrintGo.Agent.Services;

internal sealed class ApiException : Exception
{
    public ApiException(HttpStatusCode status, string code, string message) : base(message)
    {
        Status = status;
        Code = code;
    }

    public HttpStatusCode Status { get; }
    public string Code { get; }
}

/// <summary>Calls printgo-backend's /agent/* routes.</summary>
internal sealed class ApiClient : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly HttpClient _download;
    private string? _token;

    public ApiClient(string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl)) throw new InvalidOperationException("Server address is not set");
        _http = new HttpClient
        {
            BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(30),
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"PrintGoAgent/{AppInfo.Version}");
        // S3 presigned URLs must not get our Authorization header
        _download = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    }

    public void SetToken(string? token) => _token = token;

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, path.TrimStart('/'));
        if (_token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Agent", _token);
        if (body is not null) req.Content = JsonContent.Create(body, options: Json);

        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        var text = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
        {
            string code = "error", message = $"Server error {(int)res.StatusCode}";
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("error", out var e)) code = e.GetString() ?? code;
                if (doc.RootElement.TryGetProperty("message", out var m)) message = m.GetString() ?? message;
            }
            catch (JsonException)
            {
                // not JSON
            }
            throw new ApiException(res.StatusCode, code, message);
        }
        return JsonSerializer.Deserialize<T>(text, Json) ?? throw new ApiException(res.StatusCode, "empty", "Empty response from server");
    }

    public Task<PairResponse> PairAsync(string shopKey, string deviceName, CancellationToken ct = default) =>
        SendAsync<PairResponse>(HttpMethod.Post, "agent/pair", new { shopKey, deviceName, version = AppInfo.Version }, ct);

    public Task<MeResponse> MeAsync(CancellationToken ct = default) =>
        SendAsync<MeResponse>(HttpMethod.Get, "agent/me", null, ct);

    public Task<JsonElement> ReportPrintersAsync(IEnumerable<InstalledPrinter> printers, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "agent/printers", new { printers, version = AppInfo.Version }, ct);

    public Task<JsonElement> HeartbeatAsync(CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "agent/heartbeat", new { version = AppInfo.Version }, ct);

    public Task<JobsResponse> PendingJobsAsync(CancellationToken ct = default) =>
        SendAsync<JobsResponse>(HttpMethod.Get, "agent/jobs", null, ct);

    public Task<ClaimResponse> ClaimAsync(string jobId, string? printer, CancellationToken ct = default) =>
        SendAsync<ClaimResponse>(HttpMethod.Post, $"agent/jobs/{Uri.EscapeDataString(jobId)}/claim", new { printer }, ct);

    public Task<JsonElement> CompleteAsync(string jobId, int actualPages, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, $"agent/jobs/{Uri.EscapeDataString(jobId)}/complete", new { actualPages }, ct);

    public Task<JsonElement> FailAsync(string jobId, string error, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, $"agent/jobs/{Uri.EscapeDataString(jobId)}/fail",
            new { error = error.Length > 280 ? error[..280] : error }, ct);

    public async Task DownloadAsync(string url, string destination, CancellationToken ct = default)
    {
        using var res = await _download.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
        {
            throw new ApiException(res.StatusCode, "download_failed", $"Could not download the file ({(int)res.StatusCode})");
        }
        await using var src = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = File.Create(destination);
        await src.CopyToAsync(dst, ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _http.Dispose();
        _download.Dispose();
    }
}
