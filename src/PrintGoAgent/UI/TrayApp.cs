using System.Diagnostics;
using Microsoft.Win32;
using PrintGo.Agent.Printing;
using PrintGo.Agent.Services;

namespace PrintGo.Agent.UI;

/// <summary>Runs in the notification area. No main window: right-click the icon for options.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "PrintGo";

    private readonly AgentConfig _config;
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _statusItem = new() { Enabled = false };
    private readonly ToolStripMenuItem _shopItem = new() { Enabled = false };
    private readonly ToolStripMenuItem _pauseItem = new("Pause printing");
    private readonly ToolStripMenuItem _startupItem = new("Start with Windows");
    private readonly SynchronizationContext _ui;
    private AgentService? _agent;

    public TrayApp(bool startMinimized)
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _config = AgentConfig.Load();

        var menu = new ContextMenuStrip();
        menu.Items.Add(_shopItem);
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open shop panel", null, (_, _) => OpenUrl($"{AppInfo.Defaults.WebUrl.TrimEnd('/')}/admin"));
        menu.Items.Add("Check for orders now", null, (_, _) => _ = _agent?.PollAsync(CancellationToken.None));
        _pauseItem.Click += (_, _) => TogglePause();
        menu.Items.Add(_pauseItem);
        menu.Items.Add(new ToolStripSeparator());
        _startupItem.Checked = IsStartupEnabled();
        _startupItem.Click += (_, _) => SetStartup(!_startupItem.Checked);
        menu.Items.Add(_startupItem);
        menu.Items.Add("Refresh printer list", null, (_, _) => _ = _agent?.ReportPrintersAsync(true, CancellationToken.None));
        menu.Items.Add("Open log folder", null, (_, _) => OpenUrl(Log.Dir));
        menu.Items.Add("Disconnect this PC", null, (_, _) => Unpair());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());

        _tray = new NotifyIcon
        {
            Icon = Icon.ExtractAssociatedIcon(AppInfo.ExePath) ?? SystemIcons.Application,
            Text = "PrintGo",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => ShowStatus();

        if (!FilePrinter.PdfEngineAvailable)
        {
            Log.Warn("SumatraPDF.exe missing from tools folder; PDF jobs will fail");
        }

        if (_config.IsPaired) StartAgent(announce: !startMinimized);
        else BeginInvokeOnUi(ShowPairing);
    }

    private void BeginInvokeOnUi(Action action) => _ui.Post(_ => action(), null);

    private void ShowPairing()
    {
        using var form = new PairForm(_config);
        if (form.ShowDialog() == DialogResult.OK)
        {
            if (!IsStartupEnabled()) SetStartup(true);
            StartAgent(announce: true);
        }
        else if (!_config.IsPaired)
        {
            ExitApp();
        }
    }

    private void StartAgent(bool announce)
    {
        _agent?.Dispose();
        _agent = new AgentService(_config);
        _agent.StateChanged += (state, text) => BeginInvokeOnUi(() => RenderState(state, text));
        _agent.Notify += (title, text, isError) => BeginInvokeOnUi(() =>
            _tray.ShowBalloonTip(isError ? 8000 : 3000, title, text, isError ? ToolTipIcon.Warning : ToolTipIcon.Info));
        _agent.Revoked += () => BeginInvokeOnUi(OnRevoked);
        _agent.Start();
        RenderState(_agent.State, _agent.StatusText);
        if (announce)
        {
            _tray.ShowBalloonTip(4000, "PrintGo is running",
                $"Connected to {_config.ShopName}. Orders print automatically. PrintGo stays near the clock.", ToolTipIcon.Info);
        }
    }

    private void RenderState(AgentState state, string text)
    {
        _shopItem.Text = _config.ShopName ?? "PrintGo";
        _statusItem.Text = _agent is { PrintedToday: > 0 } a ? $"{text} ({a.PrintedToday} printed today)" : text;
        _pauseItem.Text = _config.Paused ? "Resume printing" : "Pause printing";
        var tip = $"PrintGo: {text}";
        _tray.Text = tip.Length > 63 ? tip[..63] : tip; // NotifyIcon limit
    }

    private void ShowStatus()
    {
        var details = $"{_config.ShopName}\n{_agent?.StatusText}\n\nPC name: {_config.DeviceName}\nVersion: {AppInfo.Version}";
        MessageBox.Show(details, "PrintGo", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void TogglePause()
    {
        if (_agent is null) return;
        _agent.SetPaused(!_config.Paused);
        RenderState(_agent.State, _agent.StatusText);
    }

    private void OnRevoked()
    {
        _agent?.Dispose();
        _agent = null;
        _config.ClearPairing();
        _tray.ShowBalloonTip(8000, "PrintGo disconnected", "This PC was removed from the shop. Enter the shop key to connect again.", ToolTipIcon.Warning);
        ShowPairing();
    }

    private void Unpair()
    {
        var answer = MessageBox.Show(
            "Disconnect this PC from the shop? Orders will stop printing here until you enter the shop key again.",
            "PrintGo", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        _agent?.Dispose();
        _agent = null;
        _config.ClearPairing();
        ShowPairing();
    }

    private static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(RunValue) is string;
    }

    private void SetStartup(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(RunValue, $"\"{AppInfo.ExePath}\" --minimized");
            else key.DeleteValue(RunValue, throwOnMissingValue: false);
            _startupItem.Checked = enabled;
        }
        catch (Exception ex)
        {
            Log.Error("Could not change startup setting", ex);
        }
    }

    private static void OpenUrl(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"Could not open {target}", ex);
        }
    }

    private void ExitApp()
    {
        _agent?.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }
}
