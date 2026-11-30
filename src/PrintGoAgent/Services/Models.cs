namespace PrintGo.Agent.Services;

// Shapes returned by printgo-backend (JSON camelCase). Only the fields the agent uses.

internal sealed record ShopRef(string Id, string Name, string? Slug);

internal sealed record PairResponse(string AgentId, string Token, ShopRef Shop, string? WsUrl);

internal sealed record PrinterChoice(List<string>? Enabled, string? Bw, string? Color)
{
    public static readonly PrinterChoice Empty = new(new List<string>(), null, null);
}

internal sealed record PlanSummary(string? Id, string? Name, bool Active, int DaysLeft);

internal sealed record MeResponse(string AgentId, ShopRef Shop, PlanSummary Plan, PrinterChoice? Printers);

internal sealed record JobFile(
    int Index,
    string Name,
    string ContentType,
    int PageCount,
    string? PageRange,
    int SelectedPages,
    int Copies,
    string Color,
    bool Duplex,
    string PaperSize);

internal sealed record JobView(
    string Id,
    string Code,
    string Status,
    string? CustomerName,
    int TotalPages,
    List<JobFile>? Files,
    string? AgentId);

internal sealed record JobsResponse(List<JobView> Jobs);

internal sealed record PrintOptions(
    int PageCount,
    string? PageRange,
    int Copies,
    string Color,
    bool Duplex,
    string PaperSize,
    string? Orientation);

internal sealed record ClaimFile(int Index, string Name, string ContentType, long Size, string DownloadUrl, PrintOptions Print);

internal sealed record ClaimResponse(JobView Job, List<ClaimFile> Files, PrinterChoice? Printers);

internal sealed record InstalledPrinter(string Name, bool IsDefault, bool? Color, bool? Duplex, List<string> PaperSizes);
