using System.Net;

namespace P2pVpnDht.Tun;

/// <summary>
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
}
