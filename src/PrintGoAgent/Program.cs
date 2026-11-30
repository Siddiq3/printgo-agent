using PrintGo.Agent.Services;
using PrintGo.Agent.UI;

namespace PrintGo.Agent;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // one copy per Windows user
        using var mutex = new Mutex(true, @"Local\PrintGoAgent", out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show("PrintGo is already running. Look for its icon near the clock.", "PrintGo",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Log.Info($"PrintGo {AppInfo.Version} starting");
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error("UI thread error", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled error", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Background task error", e.Exception);
            e.SetObserved();
        };

        ApplicationConfiguration.Initialize();
        var startMinimized = args.Contains("--minimized");
        Application.Run(new TrayApp(startMinimized));
        Log.Info("PrintGo stopped");
    }
}
