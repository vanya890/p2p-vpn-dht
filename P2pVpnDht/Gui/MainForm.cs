using Microsoft.Web.WebView2.WinForms;
using P2pVpnDht.Core;

namespace P2pVpnDht.Gui;

/// <summary>
/// Main GUI window hosting WebView2 with the React UI.
/// </summary>
public sealed class MainForm : Form
{
    private readonly WebView2 _webView;
    private readonly NotifyIcon _trayIcon;
    private readonly System.Windows.Forms.Timer _statusTimer;
    private readonly string _uiUrl;
    private bool _minimizedToTray;

    public MainForm(string uiUrl = "http://127.0.0.1:5173")
    {
        _uiUrl = uiUrl;

        Text = "P2P VPN — DHT Network";
        Size = new Size(1200, 800);
        MinimumSize = new Size(800, 600);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = CreateAppIcon();
        BackColor = Color.FromArgb(19, 24, 38);

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(19, 24, 38)
        };
        Controls.Add(_webView);
        _webView.BringToFront();

        _trayIcon = new NotifyIcon
        {
            Text = "P2P VPN",
            Icon = Icon,
            Visible = true
        };

        var trayMenu = new ContextMenuStrip();
        trayMenu.BackColor = Color.FromArgb(30, 35, 50);
        trayMenu.ForeColor = Color.White;
        trayMenu.Items.Add("Open", null, (_, _) => ShowFromTray());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Exit", null, (_, _) => { Application.Exit(); });
        _trayIcon.ContextMenuStrip = trayMenu;
        _trayIcon.DoubleClick += (_, _) => ShowFromTray();

        _statusTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        _statusTimer.Tick += (_, _) => UpdateTitle();
        _statusTimer.Start();

        Load += async (_, _) =>
        {
            try
            {
                await _webView.EnsureCoreWebView2Async(null);
                _webView.CoreWebView2.Navigate(_uiUrl);
            }
            catch (Exception ex)
            {
                _webView.Visible = false;
                var fallback = new Label
                {
                    Text = $"GUI requires WebView2 Runtime.\n\nOpen manually: {_uiUrl}\n\nError: {ex.Message}",
                    Dock = DockStyle.Fill,
                    ForeColor = Color.White,
                    Font = new Font("Segoe UI", 14),
                    TextAlign = ContentAlignment.MiddleCenter,
                    BackColor = Color.FromArgb(19, 24, 38)
                };
                Controls.Add(fallback);
                fallback.BringToFront();
            }
        };

        FormClosing += (_, _) =>
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        };
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        ShowInTaskbar = true;
        _minimizedToTray = false;
        BringToFront();
    }

    private async void UpdateTitle()
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            var json = await client.GetStringAsync($"http://127.0.0.1:{Constants.DefaultUiBridgePort}/api/status");
            var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            var ip = root.TryGetProperty("virtualIp", out var ipProp) ? ipProp.GetString() : "?";
            var peers = root.TryGetProperty("peerCount", out var pProp) ? pProp.GetInt32() : 0;
            var dht = root.TryGetProperty("dhtCount", out var dProp) ? dProp.GetInt32() : 0;
            Text = $"P2P VPN — {ip} | {peers} peers | DHT: {dht}";
            _trayIcon.Text = $"P2P VPN | {ip} | {peers}p";
        }
        catch
        {
            Text = "P2P VPN — Connecting...";
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized)
        {
            Hide();
            ShowInTaskbar = false;
            _minimizedToTray = true;
            _trayIcon.ShowBalloonTip(1000, "P2P VPN", "Running in background", ToolTipIcon.Info);
        }
    }

    private static Icon CreateAppIcon()
    {
        var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        g.FillEllipse(new SolidBrush(Color.FromArgb(59, 130, 246)), 2, 2, 28, 28);
        g.DrawString("P", new Font("Arial", 16, FontStyle.Bold), Brushes.White, 7, 3);
        return Icon.FromHandle(bmp.GetHicon());
    }
}
