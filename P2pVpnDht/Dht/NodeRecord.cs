using System.Net;
using P2pVpnDht.Core;

namespace P2pVpnDht.Dht;

/// <summary>
/// Запись об узле в DHT.
/// </summary>
public sealed record NodeRecord
{
    /// <summary>256-битный NodeID (SHA256 от public key).</summary>
    public required byte[] NodeId { get; init; }

    /// <summary>UDP endpoint.</summary>
    public required IPEndPoint Endpoint { get; init; }

    /// <summary>Последнее время подтверждения жизни узла.</summary>
    public DateTime LastSeen { get; init; } = DateTime.UtcNow;

    /// <summary>Последнее время ответа от узла.</summary>
    public DateTime LastResponded { get; init; } = DateTime.UtcNow;

    /// <summary>Количество failed ping attempts.</summary>
    public int FailedPings { get; set; } = 0;

    /// <summary>Узел считается живым если отвечал в последние 15 минут.</summary>
    public bool IsAlive => (DateTime.UtcNow - LastResponded).TotalMinutes < Constants.NodeAliveTimeoutMinutes;

    public override string ToString() => $"{Convert.ToHexString(NodeId)[..8]}... @ {Endpoint}";
}
