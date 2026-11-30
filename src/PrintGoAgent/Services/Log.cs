namespace PrintGo.Agent.Services;

/// <summary>Tiny daily-rolling file log in %LocalAppData%\PrintGo\logs (keeps 7 days).</summary>
internal static class Log
{
    private static readonly object Gate = new();
    public static string Dir { get; } = Path.Combine(AppInfo.DataDir, "logs");

    static Log()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            foreach (var old in new DirectoryInfo(Dir).GetFiles("*.log")
                         .OrderByDescending(f => f.Name).Skip(7))
            {
                old.Delete();
            }
        }
        catch
        {
            // logging must never crash the app
        }
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}: {ex}");

    private static void Write(string level, string message)
    {
        try
        {
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level,-5} {message}{Environment.NewLine}";
            lock (Gate)
            {
                File.AppendAllText(Path.Combine(Dir, $"printgo-{DateTime.Now:yyyy-MM-dd}.log"), line);
            }
        }
        catch
        {
            // ignore
        }
    }
}
