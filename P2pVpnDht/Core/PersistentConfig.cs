using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;

namespace P2pVpnDht;

/// <summary>
/// Manages persistent configuration, saving/loading from JSON file.
/// </summary>
public static class PersistentConfig
{
    private static readonly string DefaultConfigDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "P2pVpnDht");

    private static readonly string DefaultConfigPath = Path.Combine(DefaultConfigDir, "config.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static Microsoft.Extensions.Logging.ILogger? _logger;

    public static void SetLogger(Microsoft.Extensions.Logging.ILogger logger)
    {
        _logger = logger;
    }

    public static Config Load(string? configPath = null)
    {
        var path = configPath ?? DefaultConfigPath;

        if (!File.Exists(path))
            return new Config
            {
                NetworkName = "default",
                UdpPort = 9876,
                BootstrapPeers = new List<string>(),
                Mtu = 1400,
                DhtRefreshIntervalSec = 30,
                PexIntervalSec = 15,
                DhtTimeoutMs = 3000
            };

        try
        {
            var json = File.ReadAllText(path);
            var saved = JsonSerializer.Deserialize<SavedConfig>(json, JsonOpts);
            if (saved != null)
            {
                return new Config
                {
                    NetworkName = saved.NetworkName,
                    UdpPort = saved.UdpPort,
                    BootstrapPeers = saved.BootstrapPeers,
                    PrivateKeyHex = saved.PrivateKeyHex,
                    Mtu = saved.Mtu,
                    DhtRefreshIntervalSec = saved.DhtRefreshIntervalSec,
                    PexIntervalSec = saved.PexIntervalSec,
                    DhtTimeoutMs = saved.DhtTimeoutMs,
                    DebugLogging = saved.DebugLogging
                };
            }
        }
<<<<<<< HEAD
        catch
        {
            _logger?.LogWarning("Failed to load config from {Path}", path);
=======
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load persistent config from {Path}", _path);
>>>>>>> buttery-gas-origin/buttery-gas
        }

        return new Config
        {
            NetworkName = "default",
            UdpPort = 9876,
            BootstrapPeers = new List<string>()
        };
    }

    public static void Save(Config config, string? configPath = null)
    {
        var path = configPath ?? DefaultConfigPath;
        var dir = Path.GetDirectoryName(path);
        if (dir != null && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        var saved = new SavedConfig
        {
            NetworkName = config.NetworkName,
            UdpPort = config.UdpPort,
            BootstrapPeers = config.BootstrapPeers.ToList(),
            PrivateKeyHex = config.PrivateKeyHex,
            Mtu = config.Mtu,
            DhtRefreshIntervalSec = config.DhtRefreshIntervalSec,
            PexIntervalSec = config.PexIntervalSec,
            DhtTimeoutMs = config.DhtTimeoutMs,
            DebugLogging = config.DebugLogging
        };

        var json = JsonSerializer.Serialize(saved, JsonOpts);
        File.WriteAllText(path, json);
    }

    private class SavedConfig
    {
        public string NetworkName { get; set; } = "default";
        public int UdpPort { get; set; } = 9876;
        public List<string> BootstrapPeers { get; set; } = new();
        
        [JsonIgnore]
        public string? PrivateKeyHex { get; set; }
        
        public int Mtu { get; set; } = 1400;
        public int DhtRefreshIntervalSec { get; set; } = 30;
        public int PexIntervalSec { get; set; } = 15;
        public int DhtTimeoutMs { get; set; } = 3000;
        public bool DebugLogging { get; set; }
    }
}
