using System.Net;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;
using P2pVpnDht.Dht;
using P2pVpnDht.Transport;

namespace P2pVpnDht.Pex;

/// <summary>
/// Peer exchange for propagating candidate peer records.
/// PEX is a control-plane message and never forwards VPN payloads.
/// </summary>
public sealed class PexManager
{
    private readonly byte[] _nodeId;
    private readonly byte[] _networkId;
    private readonly UdpTransport _transport;
    private readonly ILogger _logger;
    private const int MaxTrackedPeers = 4096;
    private readonly Dictionary<string, NodeRecord> _knownPeers = new();
    private readonly Queue<string> _knownPeerOrder = new();
    private readonly object _lock = new();

    public Action<NodeRecord>? OnPeerDiscovered { get; set; }

    public PexManager(byte[] nodeId, byte[] networkId, UdpTransport transport, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(nodeId);
        ArgumentNullException.ThrowIfNull(networkId);
        if (nodeId.Length != 32)
            throw new ArgumentException("NodeID must be 32 bytes.", nameof(nodeId));
        if (networkId.Length != PexWireCodec.NetworkIdLength || networkId.All(value => value == 0))
            throw new ArgumentException("NetworkId must be a non-zero 32-byte SHA-256 digest.", nameof(networkId));

        _nodeId = nodeId.ToArray();
        _networkId = networkId.ToArray();
        _transport = transport;
        _logger = logger;
    }

    public Task HandleMessageAsync(IPEndPoint remote, byte[] payload)
    {
        if (!PexWireCodec.TryDeserializePeerList(payload, _networkId, out var peers))
        {
            _logger.LogDebug("Ignored malformed or foreign-network PEX payload from {Peer}", remote);
            return Task.CompletedTask;
        }

        var discovered = new List<NodeRecord>();
        lock (_lock)
        {
            foreach (var peer in peers)
            {
                if (peer.NodeId.AsSpan().SequenceEqual(_nodeId))
                    continue;

                var key = Convert.ToHexString(peer.NodeId);
                if (_knownPeers.TryGetValue(key, out var previous))
                {
                    // A peer may change its public endpoint or reveal its
                    // validated long-term key after initial discovery. Do not
                    // suppress that update merely because its NodeID is known.
                    var endpointChanged = !previous.Endpoint.Equals(peer.Endpoint);
                    var publicKeyChanged = !PublicKeysEqual(previous.PublicKey, peer.PublicKey);
                    var recordRefreshed = peer.LastSeen > previous.LastSeen;
                    if (endpointChanged || publicKeyChanged || recordRefreshed)
                    {
                        _knownPeers[key] = peer;
                        discovered.Add(peer);
                    }
                }
                else
                {
                    _knownPeers.Add(key, peer);
                    _knownPeerOrder.Enqueue(key);
                    discovered.Add(peer);

                    // PEX is untrusted discovery input. Bound the identity cache
                    // so repeated announcements cannot grow it indefinitely.
                    while (_knownPeerOrder.Count > MaxTrackedPeers)
                    {
                        var oldestKey = _knownPeerOrder.Dequeue();
                        _knownPeers.Remove(oldestKey);
                    }
                }
            }
        }

        foreach (var peer in discovered)
        {
            try
            {
                OnPeerDiscovered?.Invoke(peer);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to process PEX peer {NodeId}", Convert.ToHexString(peer.NodeId)[..8]);
            }
        }

        if (discovered.Count > 0)
            _logger.LogInformation("PEX: discovered {Count} new peers from {Remote}", discovered.Count, remote);

        return Task.CompletedTask;
    }

    private static bool PublicKeysEqual(byte[]? left, byte[]? right)
    {
        if (left is null)
            return right is null;

        return right is not null && left.AsSpan().SequenceEqual(right);
    }

    public async Task BroadcastAsync(IReadOnlyList<NodeRecord> peers, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(peers);
        if (peers.Count == 0 || ct.IsCancellationRequested)
            return;

        var destinations = peers
            .Where(peer =>
                peer.NodeId.Length == 32 &&
                !peer.NodeId.AsSpan().SequenceEqual(_nodeId) &&
                peer.Endpoint.Port is >= 1 and <= 65535)
            .GroupBy(peer => peer.Endpoint)
            .Select(group => group.First())
            .ToArray();

        if (destinations.Length == 0)
            return;

        var payload = PexWireCodec.SerializePeerList(peers, _networkId);
        var packet = new byte[1 + payload.Length];
        packet[0] = Constants.MsgPex;
        payload.CopyTo(packet, 1);

        foreach (var destination in destinations)
        {
            if (ct.IsCancellationRequested)
                break;

            try
            {
                await _transport.SendAsync(destination.Endpoint, packet, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to send PEX to {Peer}", destination.Endpoint);
            }
        }
    }
}
