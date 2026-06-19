using System.Security.Cryptography;
using System.Text;

namespace P2pVpnDht.Core;

/// <summary>
/// Вычисляет идентификатор сети из имени сети.
/// Используется для назначения IP-адресов и изоляции сетей.
/// </summary>
public static class NetworkName
{
    /// <summary>
    /// Хэш имени сети — первый байт используется как префикс подсети.
    /// </summary>
    public static byte[] Hash(string name)
    {
        return SHA256.HashData(Encoding.UTF8.GetBytes(name));
    }

    /// <summary>
    /// Получает /24 подсеть для данной сети.
    /// Возвращает первые 3 октета: 10.X.Y.*
    /// </summary>
    public static (byte b1, byte b2, byte b3) GetSubnetPrefix(string name)
    {
        var hash = Hash(name);
        return (10, hash[0], hash[1]);
    }

    /// <summary>
    /// Получает последний октет IP из NodeID (для уникальности в подсети).
    /// </summary>
    public static byte GetHostByte(byte[] nodeId)
    {
        // Берём последний байт NodeID, гарантируем 1-254
        var b = nodeId[^1];
        return (byte)Math.Max(1, Math.Min(254, (int)b));
    }

    /// <summary>
    /// Формирует полный IP-адрес пира в сети.
    /// </summary>
    public static string GetPeerIp(string networkName, byte[] nodeId)
    {
        var (b1, b2, b3) = GetSubnetPrefix(networkName);
        var b4 = GetHostByte(nodeId);
        return $"{b1}.{b2}.{b3}.{b4}";
    }
}
