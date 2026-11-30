using PrintGo.Agent.Services;

namespace PrintGo.Agent.UI;

/// <summary>First-run window: connect this PC to a shop with the 6-digit shop key.</summary>
internal sealed class PairForm : Form
{
    private static readonly Color Ink = Color.FromArgb(24, 33, 47);
    private static readonly Color Soft = Color.FromArgb(93, 104, 121);
    private static readonly Color Paper = Color.FromArgb(244, 246, 249);
    private static readonly Color Cyan = Color.FromArgb(10, 143, 209);

    private readonly AgentConfig _config;
    private readonly TextBox _key = new();
    private readonly TextBox _device = new();
    private readonly TextBox _server = new();
    private readonly Label _serverLabel = new();
    private readonly Label _status = new();
    private readonly Button _connect = new();

    public PairForm(AgentConfig config)
    {
        _config = config;
        Text = "Connect PrintGo to your shop";
        Icon = Icon.ExtractAssociatedIcon(AppInfo.ExePath);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = true;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Paper;
        Font = new Font("Segoe UI", 10f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(460, 430);
        Padding = new Padding(28);

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
        };
        Controls.Add(layout);

        layout.Controls.Add(new Label
        {
            Text = "Connect this PC to your shop",
            Font = new Font("Segoe UI Semibold", 16f),
            ForeColor = Ink,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6),
        });
        layout.Controls.Add(new Label
        {
            Text = "Open your PrintGo shop panel, go to Printers, and type the 6-digit shop key here.",
            ForeColor = Soft,
            MaximumSize = new Size(400, 0),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 18),
        });

        layout.Controls.Add(FieldLabel("Shop key"));
        _key.Font = new Font("Segoe UI Semibold", 22f);
        _key.MaxLength = 6;
        _key.Width = 220;
        _key.TextAlign = HorizontalAlignment.Center;
        _key.PlaceholderText = "000000";
        _key.KeyPress += (_, e) =>
        {
            if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true;
        };
        _key.TextChanged += (_, _) => _connect.Enabled = _key.Text.Length == 6;
        layout.Controls.Add(_key);

        layout.Controls.Add(FieldLabel("Name for this PC"));
        _device.Text = string.IsNullOrWhiteSpace(config.DeviceName) ? Environment.MachineName : config.DeviceName;
        _device.Width = 400;
        _device.MaxLength = 60;
        layout.Controls.Add(_device);

        var changeServer = new LinkLabel { Text = "Change server address", AutoSize = true, Margin = new Padding(0, 10, 0, 0), LinkColor = Cyan };
        layout.Controls.Add(changeServer);
        _serverLabel.Text = "Server address";
        _serverLabel.AutoSize = true;
        _serverLabel.ForeColor = Soft;
        _serverLabel.Visible = false;
        layout.Controls.Add(_serverLabel);
        _server.Text = config.ApiUrl;
        _server.Width = 400;
        _server.Visible = string.IsNullOrWhiteSpace(config.ApiUrl);
        _serverLabel.Visible = _server.Visible;
        layout.Controls.Add(_server);
        changeServer.LinkClicked += (_, _) =>
        {
            _server.Visible = _serverLabel.Visible = true;
            changeServer.Visible = false;
        };

        _connect.Text = "Connect";
        _connect.Enabled = false;
        _connect.Width = 400;
        _connect.Height = 44;
        _connect.FlatStyle = FlatStyle.Flat;
        _connect.FlatAppearance.BorderSize = 0;
        _connect.BackColor = Ink;
        _connect.ForeColor = Color.White;
        _connect.Font = new Font("Segoe UI Semibold", 11f);
        _connect.Margin = new Padding(0, 20, 0, 8);
        _connect.Click += async (_, _) => await ConnectAsync();
        layout.Controls.Add(_connect);
        AcceptButton = _connect;

        _status.AutoSize = true;
        _status.MaximumSize = new Size(400, 0);
        _status.ForeColor = Soft;
        layout.Controls.Add(_status);
    }

    public PairResponse? Result { get; private set; }

    private static Label FieldLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = Color.FromArgb(59, 70, 88),
        Font = new Font("Segoe UI Semibold", 9.5f),
        Margin = new Padding(0, 12, 0, 4),
    };

    private async Task ConnectAsync()
    {
        var server = _server.Text.Trim();
        if (!Uri.TryCreate(server, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps && uri.Host != "localhost")
        {
            ShowError("Enter the server address from your PrintGo setup (it starts with https://).");
            _server.Visible = _serverLabel.Visible = true;
            return;
        }

        _connect.Enabled = false;
        _connect.Text = "Connecting…";
        _status.ForeColor = Soft;
        _status.Text = "";
        try
        {
            using var api = new ApiClient(server);
            var device = string.IsNullOrWhiteSpace(_device.Text) ? Environment.MachineName : _device.Text.Trim();
            var res = await api.PairAsync(_key.Text, device);

            _config.ApiUrl = server;
            _config.DeviceName = device;
            _config.AgentId = res.AgentId;
            _config.ShopId = res.Shop.Id;
            _config.ShopName = res.Shop.Name;
            _config.WsUrl = res.WsUrl;
            _config.Token = res.Token;
            _config.Save();
            Log.Info($"Paired with shop '{res.Shop.Name}'");
            Result = res;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (ApiException ex)
        {
            ShowError(ex.Message);
        }
        catch (HttpRequestException)
        {
            ShowError("Can't reach PrintGo. Check the internet connection and try again.");
        }
        catch (Exception ex)
        {
            Log.Error("Pairing failed", ex);
            ShowError("Something went wrong. Try again.");
        }
        finally
        {
            if (Result is null)
            {
                _connect.Text = "Connect";
                _connect.Enabled = _key.Text.Length == 6;
            }
        }
    }

    private void ShowError(string message)
    {
        _status.ForeColor = Color.FromArgb(196, 48, 43);
        _status.Text = message;
    }
}
