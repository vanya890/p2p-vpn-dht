using System.Net;

namespace P2pVpnDht.Pex;

/// <summary>
/// Информация о пире для PEX.
/// </summary>
public sealed record PeerInfo
{
    public required byte[] NodeId { get; init; }
    public required IPEndPoint Endpoint { get; init; }
    public DateTime LastSeen { get; init; } = DateTime.UtcNow;
}
