using System.Reflection;
using System.Text.Json;

namespace PrintGo.Agent.Services;

internal static class AppInfo
{
    public static string Version { get; } =
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    /// <summary>%LocalAppData%\PrintGo — config, logs, temp downloads.</summary>
    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PrintGo");

    public static string ExePath => Environment.ProcessPath ?? Application.ExecutablePath;

    /// <summary>Defaults shipped next to the exe (appsettings.json).</summary>
    public static (string ApiUrl, string WebUrl) Defaults { get; } = LoadDefaults();

    private static (string, string) LoadDefaults()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var api = doc.RootElement.TryGetProperty("apiUrl", out var a) ? a.GetString() : null;
                var web = doc.RootElement.TryGetProperty("webUrl", out var w) ? w.GetString() : null;
                return (api ?? "", web ?? "https://printgo.in");
            }
        }
        catch (Exception ex)
        {
            Log.Error("Could not read appsettings.json", ex);
        }
        return ("", "https://printgo.in");
    }
}
