using System.Diagnostics;
using System.Drawing.Printing;
using PrintGo.Agent.Services;

namespace PrintGo.Agent.Printing;

/// <summary>
/// Prints PDFs through SumatraPDF (bundled in tools\, works with any Windows printer driver)
/// and images through System.Drawing.
/// </summary>
internal static class FilePrinter
{
    private static string SumatraPath => Path.Combine(AppContext.BaseDirectory, "tools", "SumatraPDF.exe");

    public static bool PdfEngineAvailable => File.Exists(SumatraPath);

    public static async Task PrintAsync(string filePath, string contentType, PrintOptions o, string printer, CancellationToken ct)
    {
        if (contentType == "application/pdf") await PrintPdfAsync(filePath, o, printer, ct).ConfigureAwait(false);
        else PrintImage(filePath, o, printer);
    }

    // ------------------------------------------------------------------ PDF
    private static async Task PrintPdfAsync(string file, PrintOptions o, string printer, CancellationToken ct)
    {
        if (!PdfEngineAvailable)
        {
            throw new InvalidOperationException("PDF printing component is missing. Reinstall PrintGo.");
        }

        // https://www.sumatrapdfreader.org/docs/Command-line-arguments  (-print-settings)
        var settings = new List<string>();
        var range = PageRange.ToSumatra(o.PageRange, Math.Max(1, o.PageCount));
        if (range is not null) settings.Add(range);
        settings.Add(o.Color == "color" ? "color" : "monochrome");
        settings.Add(o.Duplex ? "duplexlong" : "simplex");
        settings.Add("fit");
        settings.Add($"paper={SumatraPaper(o.PaperSize)}");
        if (o.Orientation == "landscape") settings.Add("landscape");
        if (o.Copies > 1) settings.Add($"{o.Copies}x");

        var psi = new ProcessStartInfo
        {
            FileName = SumatraPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        psi.ArgumentList.Add("-print-to");
        psi.ArgumentList.Add(printer);
        psi.ArgumentList.Add("-print-settings");
        psi.ArgumentList.Add(string.Join(',', settings));
        psi.ArgumentList.Add("-silent");
        psi.ArgumentList.Add("-exit-on-print");
        psi.ArgumentList.Add(file);

        Log.Info($"Printing PDF on '{printer}' with '{string.Join(',', settings)}'");
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start the PDF printer");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            await proc.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* already gone */ }
            throw new TimeoutException("The printer did not respond in 10 minutes");
        }
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"The PDF could not be printed (code {proc.ExitCode}). Check the printer is on and has paper.");
        }
    }

    private static string SumatraPaper(string size) => size switch
    {
        "A3" => "A3",
        "Letter" => "letter",
        "Legal" => "legal",
        _ => "A4",
    };

    // ------------------------------------------------------------------ images
    private static void PrintImage(string file, PrintOptions o, string printer)
    {
        using var image = Image.FromFile(file);
        using var doc = new PrintDocument
        {
            DocumentName = Path.GetFileName(file),
            PrintController = new StandardPrintController(), // no "Printing..." dialog
        };
        doc.PrinterSettings.PrinterName = printer;
        if (!doc.PrinterSettings.IsValid) throw new InvalidOperationException($"Printer '{printer}' is not available");
        doc.PrinterSettings.Copies = (short)Math.Clamp(o.Copies, 1, 100);
        doc.DefaultPageSettings.Color = o.Color == "color" && doc.PrinterSettings.SupportsColor;
        doc.DefaultPageSettings.Landscape = o.Orientation == "landscape" || (o.Orientation is null && image.Width > image.Height);

        var wanted = o.PaperSize switch
        {
            "A3" => PaperKind.A3,
            "Letter" => PaperKind.Letter,
            "Legal" => PaperKind.Legal,
            _ => PaperKind.A4,
        };
        foreach (PaperSize size in doc.PrinterSettings.PaperSizes)
        {
            if (size.Kind == wanted)
            {
                doc.DefaultPageSettings.PaperSize = size;
                break;
            }
        }

        doc.PrintPage += (_, e) =>
        {
            var g = e.Graphics!;
            var area = e.MarginBounds;
            var scale = Math.Min((double)area.Width / image.Width, (double)area.Height / image.Height);
            var w = (int)(image.Width * scale);
            var h = (int)(image.Height * scale);
            var x = area.Left + (area.Width - w) / 2;
            var y = area.Top + (area.Height - h) / 2;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(image, new Rectangle(x, y, w, h));
            e.HasMorePages = false;
        };

        Log.Info($"Printing image on '{printer}', {o.Copies} copies, {(doc.DefaultPageSettings.Color ? "colour" : "B&W")}");
        doc.Print();
    }
}
