using System.Drawing.Printing;
using PrintGo.Agent.Services;

namespace PrintGo.Agent.Printing;

/// <summary>Printers installed in Windows, as reported to the shop panel.</summary>
internal static class PrinterCatalog
{
    private static readonly Dictionary<PaperKind, string> KnownSizes = new()
    {
        [PaperKind.A4] = "A4",
        [PaperKind.A3] = "A3",
        [PaperKind.Letter] = "Letter",
        [PaperKind.Legal] = "Legal",
    };

    // Virtual printers that can't produce paper
    private static readonly string[] Virtual =
    {
        "Microsoft Print to PDF", "Microsoft XPS Document Writer", "OneNote", "Fax", "Send To OneNote",
    };

    public static string? WindowsDefault()
    {
        try
        {
            return new PrinterSettings().PrinterName;
        }
        catch
        {
            return null;
        }
    }

    public static List<InstalledPrinter> List(bool includeVirtual = false)
    {
        var result = new List<InstalledPrinter>();
        var defaultName = WindowsDefault();
        foreach (string name in PrinterSettings.InstalledPrinters)
        {
            if (!includeVirtual && Virtual.Any(v => name.StartsWith(v, StringComparison.OrdinalIgnoreCase))) continue;
            bool? color = null, duplex = null;
            var sizes = new List<string>();
            try
            {
                var ps = new PrinterSettings { PrinterName = name };
                if (!ps.IsValid) continue;
                color = ps.SupportsColor;
                duplex = ps.CanDuplex;
                foreach (PaperSize size in ps.PaperSizes)
                {
                    if (KnownSizes.TryGetValue(size.Kind, out var label) && !sizes.Contains(label)) sizes.Add(label);
                }
            }
            catch (Exception ex)
            {
                // network printers that are offline can throw here; still list them
                Log.Warn($"Could not read details of printer '{name}': {ex.Message}");
            }
            result.Add(new InstalledPrinter(name, name == defaultName, color, duplex, sizes));
        }
        return result;
    }

    public static bool Exists(string? name) =>
        !string.IsNullOrEmpty(name) && PrinterSettings.InstalledPrinters.Cast<string>().Any(p => p == name);

    /// <summary>
    /// Printer for a job: the shop's colour or B&W choice, then any enabled printer, then the Windows default.
    /// </summary>
    public static string? Pick(PrinterChoice? choice, bool needsColor)
    {
        var preferred = needsColor ? choice?.Color : choice?.Bw;
        if (Exists(preferred)) return preferred;
        var fallback = needsColor ? choice?.Bw : choice?.Color;
        if (Exists(fallback)) return fallback;
        var enabled = choice?.Enabled?.FirstOrDefault(Exists);
        if (enabled is not null) return enabled;
        var def = WindowsDefault();
        return Exists(def) ? def : null;
    }
}
