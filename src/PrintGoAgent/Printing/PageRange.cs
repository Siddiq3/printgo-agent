using System.Text;
using System.Text.RegularExpressions;

namespace PrintGo.Agent.Printing;

/// <summary>Turns a customer page range ("1-3, 5, 8-") into SumatraPDF's format ("1-3,5,8-12").</summary>
internal static partial class PageRange
{
    [GeneratedRegex(@"^(\d+)\s*(?:-\s*(\d*))?$")]
    private static partial Regex Part();

    public static string? ToSumatra(string? range, int pageCount)
    {
        if (string.IsNullOrWhiteSpace(range) || range.Trim().Equals("all", StringComparison.OrdinalIgnoreCase)) return null;
        var sb = new StringBuilder();
        foreach (var raw in range.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = Part().Match(raw);
            if (!m.Success) throw new FormatException($"Invalid page range '{raw}'");
            var from = int.Parse(m.Groups[1].Value);
            var to = !m.Groups[2].Success ? from : m.Groups[2].Value.Length == 0 ? pageCount : int.Parse(m.Groups[2].Value);
            from = Math.Clamp(from, 1, pageCount);
            to = Math.Clamp(to, from, pageCount);
            if (sb.Length > 0) sb.Append(',');
            sb.Append(from == to ? $"{from}" : $"{from}-{to}");
        }
        return sb.Length == 0 ? null : sb.ToString();
    }
}
