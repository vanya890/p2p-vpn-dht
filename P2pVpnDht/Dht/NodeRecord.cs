using System.Net;
using P2pVpnDht.Core;

namespace P2pVpnDht.Dht;

/// <summary>
/// Запись об узле в DHT.
/// </summary>
public sealed record NodeRecord
{
    public required byte[] NodeId { get; init; }

    public required IPEndPoint Endpoint { get; init; }

    /// <summary>
    /// Peer's 64-byte P-256 public key (X||Y). Required by the handshake initiator
    /// to derive the shared secret. Null until learned from a handshake/PEX exchange.
    /// </summary>
    public byte[]? PublicKey { get; init; }

    public DateTime LastSeen { get; init; } = DateTime.UtcNow;

    public DateTime LastResponded { get; init; } = DateTime.UtcNow;

    public int FailedPings { get; set; } = 0;

    public bool IsAlive => (DateTime.UtcNow - LastResponded).TotalMinutes < Constants.NodeAliveTimeoutMinutes;

    /// <summary>
    /// Create a new record with updated NodeId, preserving other fields.
    /// </summary>
    public NodeRecord WithNodeId(byte[] newNodeId)
    {
        return this with { NodeId = newNodeId };
    }

    public override string ToString() => $"{Convert.ToHexString(NodeId)[..8]}... @ {Endpoint}";
}
