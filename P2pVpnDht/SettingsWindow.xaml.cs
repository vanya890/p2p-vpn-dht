using System.Text.Json;
using System.Windows;

namespace P2pVpnDht;

public partial class SettingsWindow : Window
{
    private const string SettingsFile = "settings.json";

    public SettingsWindow()
    {
        InitializeComponent();
        LoadSettings();
    }

    private void LoadSettings()
    {
        if (!File.Exists(SettingsFile)) return;

        try
        {
            var json = File.ReadAllText(SettingsFile);
            var settings = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (settings == null) return;

            if (settings.TryGetValue("Port", out var port)) PortBox.Text = port;
            if (settings.TryGetValue("Mtu", out var mtu)) MtuBox.Text = mtu;
            if (settings.TryGetValue("MaxPeers", out var maxPeers)) MaxPeersBox.Text = maxPeers;
            if (settings.TryGetValue("DhtRefreshSec", out var dhtRefresh)) DhtRefreshBox.Text = dhtRefresh;
            if (settings.TryGetValue("DhtTimeoutMs", out var dhtTimeout)) DhtTimeoutBox.Text = dhtTimeout;
            if (settings.TryGetValue("PexIntervalSec", out var pexInterval)) PexIntervalBox.Text = pexInterval;
            if (settings.TryGetValue("DebugLogging", out var debug)) DebugLoggingBox.IsChecked = debug == "true";
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to load settings");
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var settings = new Dictionary<string, string>
        {
            ["Port"] = PortBox.Text,
            ["Mtu"] = MtuBox.Text,
            ["MaxPeers"] = MaxPeersBox.Text,
            ["DhtRefreshSec"] = DhtRefreshBox.Text,
            ["DhtTimeoutMs"] = DhtTimeoutBox.Text,
            ["PexIntervalSec"] = PexIntervalBox.Text,
            ["DebugLogging"] = DebugLoggingBox.IsChecked == true ? "true" : "false"
        };

        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(SettingsFile, json);

        MessageBox.Show("Настройки сохранены", "P2P VPN DHT", MessageBoxButton.OK, MessageBoxImage.Information);
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
