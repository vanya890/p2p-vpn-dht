<<<<<<< HEAD
using System.Collections.Concurrent;
using P2pVpnDht.Core;
=======
using System.Net;
>>>>>>> ddedbf7c35d313d55f73d591a0c40fcb77a8f4a2

namespace P2pVpnDht.Tun;

/// <summary>
<<<<<<< HEAD
/// Manages virtual IP addresses for peers in a VPN network.
/// Each network gets a /24 subnet derived from its name hash.
/// </summary>
public sealed class IpPool
{
    private readonly string _networkName;
    private readonly byte[] _subnetPrefix;
    private readonly ConcurrentDictionary<string, string> _assignedIps = new();
    private int _nextHostByte;
    private readonly object _poolLock = new();

    public IpPool(string networkName)
    {
        _networkName = networkName;
        _subnetPrefix = ComputeSubnet(networkName);
        _nextHostByte = Random.Shared.Next(2, 200);
    }

    public string SubnetCidr => $"{_subnetPrefix[0]}.{_subnetPrefix[1]}.{_subnetPrefix[2]}.0/24";
    public string SubnetMask => Constants.SubnetMask;

    /// <summary>
    /// Assigns a virtual IP to a node based on its NodeId hex string.
    /// </summary>
    public string AssignIp(byte[] nodeId)
    {
        var key = Convert.ToHexString(nodeId);
        if (_assignedIps.TryGetValue(key, out var existing))
            return existing;

        lock (_poolLock)
        {
            // Повторная проверка под блокировкой (double-check)
            if (_assignedIps.TryGetValue(key, out existing))
                return existing;

            var hostByte = (byte)(_nextHostByte++);
            if (_nextHostByte > 254) _nextHostByte = 2;

            var ip = $"{_subnetPrefix[0]}.{_subnetPrefix[1]}.{_subnetPrefix[2]}.{hostByte}";
            _assignedIps[key] = ip;
            return ip;
        }
    }

    /// <summary>
    /// Assigns an IP based on a string key (e.g., NodeId hex).
    /// </summary>
    public string AssignIp(string key)
    {
        if (_assignedIps.TryGetValue(key, out var existing))
            return existing;

        lock (_poolLock)
        {
            // Повторная проверка под блокировкой (double-check)
            if (_assignedIps.TryGetValue(key, out existing))
                return existing;

            var hostByte = (byte)(_nextHostByte++);
            if (_nextHostByte > 254) _nextHostByte = 2;

            var ip = $"{_subnetPrefix[0]}.{_subnetPrefix[1]}.{_subnetPrefix[2]}.{hostByte}";
            _assignedIps[key] = ip;
            return ip;
        }
    }

    /// <summary>
    /// Gets the IP assigned to a specific NodeId, or null if not assigned.
    /// </summary>
    public string? GetIp(byte[] nodeId)
    {
        var key = Convert.ToHexString(nodeId);
        _assignedIps.TryGetValue(key, out var ip);
        return ip;
    }

    /// <summary>
    /// Gets the IP for a key, or null.
    /// </summary>
    public string? GetIp(string key)
    {
        _assignedIps.TryGetValue(key, out var ip);
        return ip;
    }

    /// <summary>
    /// Releases the IP assigned to a NodeId.
    /// </summary>
    public void ReleaseIp(byte[] nodeId)
    {
        var key = Convert.ToHexString(nodeId);
        _assignedIps.TryRemove(key, out _);
    }

    /// <summary>
    /// Gets all assigned IPs as (NodeIdKey, IpAddress) pairs.
    /// </summary>
    public IReadOnlyDictionary<string, string> GetAllAssigned() => _assignedIps;

    /// <summary>
    /// Checks if an IP belongs to this pool's subnet.
    /// </summary>
    public bool IsInSubnet(string ip)
    {
        if (!System.Net.IPAddress.TryParse(ip, out var addr)) return false;
        var bytes = addr.GetAddressBytes();
        return bytes[0] == _subnetPrefix[0] &&
               bytes[1] == _subnetPrefix[1] &&
               bytes[2] == _subnetPrefix[2];
    }

    /// <summary>
    /// Looks up the NodeIdKey by virtual IP.
    /// </summary>
    public string? FindKeyByIp(string ip)
    {
        foreach (var kv in _assignedIps)
        {
            if (kv.Value == ip) return kv.Key;
        }
        return null;
    }

    private static byte[] ComputeSubnet(string networkName)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(networkName));
        return new byte[] { Constants.PrivateIpPrefix, hash[0], hash[1] };
    }
=======
/// Управление IP-пулом для P2P VPN сети.
/// Каждый пир получает уникальный IP из подсети /24.
/// </summary>
public static class IpPool
{
    /// <summary>
    /// Вычисляет IP-адрес для пира на основе его NodeID.
    /// Формат: 10.X.Y.Z, где X,Y — хэш имени сети, Z — хэш NodeID.
    /// </summary>
    public static IPAddress GetPeerIp(string networkName, byte[] nodeId)
    {
        var networkHash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(networkName));

        var b1 = (byte)10;
        var b2 = networkHash[0];
        var b3 = networkHash[1];
        var b4 = ComputeHostByte(nodeId);

        return new IPAddress(new[] { b1, b2, b3, b4 });
    }

    /// <summary>
    /// Вычисляет последний октет IP (1-254) из NodeID.
    /// </summary>
    private static byte ComputeHostByte(byte[] nodeId)
    {
        // XOR всех байт NodeID для получения одного байта
        byte result = 0;
        foreach (var b in nodeId)
            result ^= b;

        // Гарантируем диапазон 1-254
        return (byte)Math.Max(1, Math.Min(254, result));
    }

    /// <summary>
    /// Получает subnet mask для /24 сети.
    /// </summary>
    public static IPAddress GetSubnetMask() => new IPAddress(new[] { 255, 255, 255, 0 });

    /// <summary>
    /// Получает network address для данной подсети.
    /// </summary>
    public static IPAddress GetNetworkAddress(IPAddress peerIp) =>
        new IPAddress(new[] { peerIp.GetAddressBytes()[0], peerIp.GetAddressBytes()[1], peerIp.GetAddressBytes()[2], 0 });

    /// <summary>
    /// Получает broadcast address для данной подсети.
    /// </summary>
    public static IPAddress GetBroadcastAddress(IPAddress peerIp) =>
        new IPAddress(new[] { peerIp.GetAddressBytes()[0], peerIp.GetAddressBytes()[1], peerIp.GetAddressBytes()[2], 255 });
>>>>>>> ddedbf7c35d313d55f73d591a0c40fcb77a8f4a2
}
