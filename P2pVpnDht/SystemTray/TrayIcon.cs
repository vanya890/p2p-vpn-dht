using System.Drawing;
using System.Net;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;

namespace P2pVpnDht.SystemTray;

/// <summary>
/// Windows system tray icon using WinForms NotifyIcon.
/// Shows status, peer count, and provides quick actions.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Node _node;
    private readonly ILogger _logger;
    private readonly System.Windows.Forms.NotifyIcon _trayIcon;
    private bool _disposed;

    public event Action? OnShowConsole;
    public event Action? OnExit;

    public TrayIcon(Node node, ILogger logger)
    {
        _node = node;
        _logger = logger;

        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "P2P VPN - Starting...",
            Visible = true,
            Icon = CreateIcon()
        };

        var contextMenu = new System.Windows.Forms.ContextMenuStrip();

        var showItem = new System.Windows.Forms.ToolStripMenuItem("Open Console");
        showItem.Click += (_, _) => OnShowConsole?.Invoke();
        contextMenu.Items.Add(showItem);

        contextMenu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        var statusItem = new System.Windows.Forms.ToolStripMenuItem("Status");
        statusItem.Click += (_, _) => ShowStatus();
        contextMenu.Items.Add(statusItem);

        var copyIpItem = new System.Windows.Forms.ToolStripMenuItem("Copy Virtual IP");
        copyIpItem.Click += (_, _) =>
        {
            try { System.Windows.Forms.Clipboard.SetText(_node.VirtualIp); }
            catch (Exception ex) { _logger?.LogWarning(ex, "Failed to copy virtual IP to clipboard"); }
        };
        contextMenu.Items.Add(copyIpItem);

        var copyIdItem = new System.Windows.Forms.ToolStripMenuItem("Copy Node ID");
        copyIdItem.Click += (_, _) =>
        {
            try { System.Windows.Forms.Clipboard.SetText(_node.NodeIdHex); }
            catch (Exception ex) { _logger?.LogWarning(ex, "Failed to copy node ID to clipboard"); }
        };
        contextMenu.Items.Add(copyIdItem);

        contextMenu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

        var exitItem = new System.Windows.Forms.ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => OnExit?.Invoke();
        contextMenu.Items.Add(exitItem);

        _trayIcon.ContextMenuStrip = contextMenu;

        _trayIcon.DoubleClick += (_, _) => OnShowConsole?.Invoke();

        _trayIcon.BalloonTipTitle = "P2P VPN";
        _trayIcon.BalloonTipIcon = System.Windows.Forms.ToolTipIcon.Info;
    }

    public void UpdateStatus()
    {
        var peerCount = _node.PeerCount;
        var text = $"P2P VPN | {_node.VirtualIp} | {peerCount} peers";
        if (text.Length > Constants.TrayTextMaxLength) text = text[..Constants.TrayTextMaxLength];

        _trayIcon.Text = text;
    }

    public void ShowBalloon(string title, string message, BalloonType type = BalloonType.Info)
    {
        var tipIcon = type switch
        {
            BalloonType.Error => System.Windows.Forms.ToolTipIcon.Error,
            BalloonType.Warning => System.Windows.Forms.ToolTipIcon.Warning,
            _ => System.Windows.Forms.ToolTipIcon.Info
        };

        _trayIcon.BalloonTipTitle = title;
        _trayIcon.BalloonTipText = message;
        _trayIcon.BalloonTipIcon = tipIcon;
        _trayIcon.ShowBalloonTip(3000);
    }

    private void ShowStatus()
    {
        var peers = _node.Connections;
        var alive = peers.Values.Count(p => p.IsAlive);
        var dht = _node.Dht.PeerCount;

        var message = $"Node: {_node.NodeIdHex}...\n" +
                      $"IP: {_node.VirtualIp}\n" +
                      $"Network: {_node.Config.NetworkName}\n" +
                      $"Active peers: {alive}\n" +
                      $"DHT known: {dht}";

        ShowBalloon("P2P VPN Status", message);
    }

    private static Icon CreateIcon()
    {
        var bmp = new Bitmap(16, 16);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.FillEllipse(new SolidBrush(Color.FromArgb(59, 130, 246)), 2, 2, 12, 12);
        g.DrawString("P", new Font("Arial", 8, FontStyle.Bold), Brushes.White, 3, 1);
        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
    }
}

public enum BalloonType
{
    Info,
    Warning,
    Error
}
