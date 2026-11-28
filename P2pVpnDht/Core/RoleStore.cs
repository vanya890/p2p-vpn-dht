using System.Collections.Concurrent;
using System.Text.Json;
using System.IO;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace P2pVpnDht.Core;

public enum NetworkRole
{
    Member = 0,
    Admin = 1,
    Owner = 2
}

public sealed class RoleStore
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, NetworkRole>> _roles = new();
    private readonly string _path;
    private readonly object _lock = new();
    private readonly ILogger<RoleStore> _logger;

    public RoleStore(string? configDir = null)
    {
        var dir = configDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Constants.AppDataFolder);
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "roles.json");
        _logger = NullLogger<RoleStore>.Instance;
        Load();
    }

    public NetworkRole GetRole(string networkName, string nodeId)
    {
        lock (_lock)
        {
            if (_roles.TryGetValue(networkName, out var network) && network.TryGetValue(nodeId, out var role))
                return role;
            return NetworkRole.Member;
        }
    }

    public IReadOnlyDictionary<string, NetworkRole> GetNetworkRoles(string networkName)
    {
        lock (_lock)
        {
            if (_roles.TryGetValue(networkName, out var network))
                return network.ToDictionary(kv => kv.Key, kv => kv.Value);
            return new Dictionary<string, NetworkRole>();
        }
    }

    public void SetRole(string networkName, string nodeId, NetworkRole role)
    {
        lock (_lock)
        {
            var network = _roles.GetOrAdd(networkName, _ => new ConcurrentDictionary<string, NetworkRole>());
            network[nodeId] = role;
            Save();
        }
    }

    public void AssignOwner(string networkName, string nodeId)
    {
        lock (_lock)
        {
            var network = _roles.GetOrAdd(networkName, _ => new ConcurrentDictionary<string, NetworkRole>());
            network[nodeId] = NetworkRole.Owner;
            Save();
        }
    }

    public bool RemoveRole(string networkName, string nodeId)
    {
        lock (_lock)
        {
            if (_roles.TryGetValue(networkName, out var network) && network.TryRemove(nodeId, out _))
            {
                Save();
                return true;
            }
            return false;
        }
    }

    public bool CanDeleteChannel(string networkName, string nodeId)
    {
        var role = GetRole(networkName, nodeId);
        return role >= NetworkRole.Admin;
    }

    public bool CanKickMember(string networkName, string nodeId)
    {
        var role = GetRole(networkName, nodeId);
        return role >= NetworkRole.Admin;
    }

    public bool CanPromoteMember(string networkName, string operatorNodeId, string targetNodeId)
    {
        var opRole = GetRole(networkName, operatorNodeId);
        var targetRole = GetRole(networkName, targetNodeId);
        if (opRole < NetworkRole.Admin) return false;
        if (opRole == NetworkRole.Admin && targetRole >= NetworkRole.Admin) return false;
        return true;
    }

    public bool CanDemoteMember(string networkName, string operatorNodeId, string targetNodeId)
    {
        var opRole = GetRole(networkName, operatorNodeId);
        var targetRole = GetRole(networkName, targetNodeId);
        if (opRole < NetworkRole.Admin) return false;
        if (targetRole >= NetworkRole.Owner) return false;
        if (opRole == NetworkRole.Admin && targetRole == NetworkRole.Admin) return false;
        return true;
    }

    public bool CanEditMessage(string networkName, string nodeId, string senderNodeId)
    {
        if (nodeId == senderNodeId) return true;
        var role = GetRole(networkName, nodeId);
        return role >= NetworkRole.Admin;
    }

    public bool CanDeleteMessage(string networkName, string nodeId, string senderNodeId)
    {
        if (nodeId == senderNodeId) return true;
        var role = GetRole(networkName, nodeId);
        return role >= NetworkRole.Admin;
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var json = File.ReadAllText(_path);
                var data = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, int>>>(json);
                if (data != null)
                {
                    foreach (var kv in data)
                    {
                        var network = new ConcurrentDictionary<string, NetworkRole>();
                        foreach (var roleKv in kv.Value)
                            network[roleKv.Key] = (NetworkRole)roleKv.Value;
                        _roles[kv.Key] = network;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load roles from {Path}", _path);
        }
    }

    private void Save()
    {
        try
        {
            var data = _roles.ToDictionary(kv => kv.Key, kv => kv.Value.ToDictionary(r => r.Key, r => (int)r.Value));
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_path, json);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save roles to {Path}", _path);
        }
    }
}
