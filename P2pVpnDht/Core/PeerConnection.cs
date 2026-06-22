using System.Net;

namespace P2pVpnDht.Core;

/// <summary>
/// State of a connection to a remote peer.
/// </summary>
public sealed class PeerConnection : IDisposable
{
    private DateTime _lastActivity;

    public Dht.NodeRecord Record { get; }
    public string VirtualIp { get; }
    public DateTime ConnectedAt { get; }
    public DateTime LastActivity
    {
        get => _lastActivity;
        set => _lastActivity = value;
    }

    public bool IsAlive => (DateTime.UtcNow - _lastActivity).TotalMinutes < Constants.PeerAliveTimeoutMinutes;

    public PeerConnection(Dht.NodeRecord record, string virtualIp)
    {
        Record = record;
        VirtualIp = virtualIp;
        ConnectedAt = DateTime.UtcNow;
        _lastActivity = DateTime.UtcNow;
    }

    public override string ToString() =>
        $"{Convert.ToHexString(Record.NodeId)[..8]}... @ {Record.Endpoint} -> {VirtualIp}";

    public void Dispose() { }
}
