using System.Buffers.Binary;
using System.Net;
using System.IO;
using System.Buffers;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Dht;
using P2pVpnDht.Transport;

namespace P2pVpnDht.Pex;

/// <summary>
/// Peer Exchange: обмен списками пиров с подключёнными узлами.
/// </summary>
public sealed class PexManager
{
    private readonly byte[] _nodeId;
    private readonly UdpTransport _transport;
    private readonly ILogger _logger;
    private readonly HashSet<string> _knownPeerKeys = new();
    private readonly object _lock = new();

    /// <summary>
    /// Invoked for each newly discovered peer so the caller can add it to the
    /// DHT routing table and trigger connection maintenance. Without this, PEX
    /// would only log discoveries and never actually expand connectivity.
    /// </summary>
    public Action<NodeRecord>? OnPeerDiscovered { get; set; }

    public PexManager(byte[] nodeId, UdpTransport transport, ILogger logger)
    {
        _nodeId = nodeId;
        _transport = transport;
        _logger = logger;
    }

    /// <summary>
    /// Обрабатывает входящее PEX-сообщение.
    /// Формат: peerCount(2) + [nodeId(32) + ip(16) + port(2) + lastSeen(4) + pubKeyFlag(1) + pubKey(0|64)] * N
    /// </summary>
    public Task HandleMessageAsync(IPEndPoint remote, byte[] payload)
    {
        if (payload.Length < 2) return Task.CompletedTask;

        var count = BinaryPrimitives.ReadUInt16BigEndian(payload);
        var offset = 2;
        const int entrySize = 32 + 16 + 2 + 4 + 1;
        var newPeers = 0;

        for (int i = 0; i < count && offset + entrySize <= payload.Length; i++)
        {
            var peerNodeId = payload.AsSpan(offset, 32).ToArray();
            offset += 32;

            var ipBytes = payload.AsSpan(offset, 16).ToArray();
            offset += 16;
            var ip = new IPAddress(ipBytes);

            var port = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(offset, 2));
            offset += 2;

            var lastSeen = BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(offset, 4));
            offset += 4;

            var hasPubKey = payload[offset] != 0;
            offset += 1;
            byte[]? pubKey = null;
            if (hasPubKey)
            {
                if (offset + 64 > payload.Length) break;
                pubKey = payload.AsSpan(offset, 64).ToArray();
                offset += 64;
            }

            var key = Convert.ToHexString(peerNodeId);
            lock (_lock)
            {
                if (!_knownPeerKeys.Contains(key) && !peerNodeId.AsSpan().SequenceEqual(_nodeId))
                {
                    _knownPeerKeys.Add(key);
                    newPeers++;
                    _logger.LogDebug("PEX discovered peer: {Peer} @ {Endpoint}", key[..8], new IPEndPoint(ip, port));
                    var record = new NodeRecord
                    {
                        NodeId = peerNodeId,
                        Endpoint = new IPEndPoint(ip, port),
                        LastSeen = DateTimeOffset.FromUnixTimeSeconds(lastSeen).UtcDateTime,
                        PublicKey = pubKey
                    };
                    OnPeerDiscovered?.Invoke(record);
                }
            }
        }

        if (newPeers > 0)
            _logger.LogInformation("PEX: {Count} new peers from {Remote}", newPeers, remote);

        return Task.CompletedTask;
    }

    /// <summary>
    /// Broadcast: отправляет список известных пиров всем известным пирам.
    /// </summary>
    public async Task BroadcastAsync(IReadOnlyList<NodeRecord> peers, CancellationToken ct)
    {
        if (peers.Count == 0) return;

        var payload = SerializePeerList(peers);

        foreach (var peer in peers)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                await _transport.SendAsync(peer.Endpoint, payload, ct);
            }
            catch
            {
                // Игнорируем ошибки отправки
            }
        }
    }

    private static byte[] SerializePeerList(IReadOnlyList<NodeRecord> peers)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write((ushort)Math.Min(peers.Count, ushort.MaxValue));

        foreach (var p in peers)
        {
            bw.Write(p.NodeId);
            var ipBytes = p.Endpoint.Address.GetAddressBytes();
            if (ipBytes.Length == 4)
            {
                bw.Write(ipBytes);
                bw.Write(new byte[12]);
            }
            else
            {
                bw.Write(ipBytes);
            }
            bw.Write((ushort)p.Endpoint.Port);
            bw.Write((uint)new DateTimeOffset(p.LastSeen).ToUnixTimeSeconds());

            // Include the public key so peers can initiate handshakes.
            var pubKey = p.PublicKey;
            bw.Write((byte)(pubKey != null && pubKey.Length >= 64 ? 1 : 0));
            if (pubKey != null && pubKey.Length >= 64)
                bw.Write(pubKey, 0, 64);
        }

        return ms.ToArray();
    }
}
