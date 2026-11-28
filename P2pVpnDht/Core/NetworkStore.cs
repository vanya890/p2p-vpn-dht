using System.Text.Json;
using System.IO;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace P2pVpnDht.Core;

/// <summary>
/// Persistently stores the list of known networks across restarts.
/// </summary>
public sealed class NetworkStore
{
    private readonly string _path;
    private List<string> _networks = new();
    private readonly object _lock = new();
    private readonly ILogger<NetworkStore> _logger;

    public NetworkStore()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "P2pVpnDht");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "networks.json");
        _logger = NullLogger<NetworkStore>.Instance;
        Load();
    }

    public IReadOnlyList<string> Networks { get { lock (_lock) return _networks.ToList(); } }

    public void Add(string name)
    {
        lock (_lock)
        {
            if (!_networks.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                _networks.Add(name);
                Save();
            }
        }
    }

    public void Remove(string name)
    {
        lock (_lock)
        {
            _networks.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
            Save();
        }
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var json = File.ReadAllText(_path);
                _networks = JsonSerializer.Deserialize<List<string>>(json) ?? new();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load networks from {Path}", _path);
            _networks = new();
        }
    }

    private void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(_networks, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_path, json);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save networks to {Path}", _path);
        }
    }
}
