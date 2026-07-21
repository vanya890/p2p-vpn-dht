using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;
using P2pVpnDht.Transport;

namespace P2pVpnDht.Dht;

/// <summary>
/// Kademlia DHT engine. PING, PONG, FIND_NODE, NODES.
/// </summary>
public sealed class KademliaEngine
{
    private readonly byte[] _nodeId;
    private readonly UdpTransport _transport;
    private readonly Config _config;
    private readonly ILogger _logger;
    private readonly RoutingTable _table;
    private readonly Dictionary<Guid, TaskCompletionSource<byte[]>> _pendingRequests = new();
    private readonly object _pendingLock = new();
    private readonly ConcurrentDictionary<string, (int Count, long WindowStartMs)> _peerRateLimit = new();
    private const int MaxMessagesPerPeerPerSecond = 20;

    private const byte MsgPing = 0x01;
    private const byte MsgPong = 0x02;
    private const byte MsgFindNode = 0x03;
    private const byte MsgNodes = 0x04;

    public KademliaEngine(byte[] nodeId, UdpTransport transport, Config config, ILogger logger)
    {
        _nodeId = nodeId;
        _transport = transport;
        _config = config;
        _logger = logger;
        _table = new RoutingTable(nodeId, Constants.DhtKBucketSize);
    }

    public int PeerCount => _table.TotalCount;

    public async Task BootstrapAsync(IPEndPoint bootstrap, CancellationToken ct)
    {
        // Store with zero NodeId for DHT routing — will be updated when real NodeId arrives
        var record = new NodeRecord { NodeId = new byte[32], Endpoint = bootstrap };
        _table.AddOrUpdate(record);

        var pong = await SendPingAsync(bootstrap, ct);
        if (pong != null)
        {
            _logger.LogInformation("Bootstrap peer responded: {Peer}", bootstrap);
            await SendFindNodeAsync(bootstrap, _nodeId, ct);
        }
    }

    private bool IsPeerRateLimited(IPEndPoint remote)
    {
        var key = remote.ToString();
        var now = Environment.TickCount64;
        var entry = _peerRateLimit.AddOrUpdate(key,
            _ => (1, now),
            (_, existing) =>
            {
                if (now - existing.WindowStartMs > 1000)
                    return (1, now);
                return (existing.Count + 1, existing.WindowStartMs);
            });
        return entry.Count > MaxMessagesPerPeerPerSecond;
    }

    public async Task HandleMessageAsync(IPEndPoint remote, byte[] payload)
    {
        if (payload.Length < 49) return;

        if (IsPeerRateLimited(remote))
        {
            _logger.LogDebug("Rate limited peer {Peer}", remote);
            return;
        }

        var msgType = payload[0];
        var txid = payload[1..17];
        var senderNodeId = payload[17..49];

        var hasRealId = senderNodeId.Any(b => b != 0);

        if (Environment.GetEnvironmentVariable("P2PVPN_DHT_DEBUG") == "1")
        {
            var isZero = senderNodeId.All(b => b == 0);
            if (isZero || remote.ToString().Contains("192.168"))
                Console.WriteLine($"[DHT {Convert.ToHexString(_nodeId)[..2]}] recv from {remote} type={msgType} sender={Convert.ToHexString(senderNodeId)} payload={Convert.ToHexString(payload)}");
        }

        if (hasRealId)
        {
            // A peer revealed its real NodeId. Reconcile across endpoints: the same
            // peer may be reachable via loopback (127.0.0.1) and a LAN IP, and the
            // source interface can differ between messages. Promote any existing
            // zero-NodeId bootstrap record at this endpoint to the real NodeId, and
            // drop stale zero-NodeId duplicates so connection maintenance sees the
            // real identity.
            _table.RemoveZeroIdAtEndpoint(remote);
            _table.AddOrUpdate(new NodeRecord { NodeId = senderNodeId.ToArray(), Endpoint = remote });
        }
        else
        {
            // Zero NodeId (e.g. an early PING before identity is known). Only keep
            // it if we don't already have a real-NodeId record for this endpoint —
            // otherwise a later zero-NodeId message would overwrite the real one.
            if (!_table.HasRecordAtEndpoint(remote))
                _table.AddOrUpdate(new NodeRecord { NodeId = senderNodeId.ToArray(), Endpoint = remote });
        }

        switch (msgType)
        {
            case MsgPing:
                await HandlePingAsync(remote, txid);
                break;
            case MsgPong:
                HandlePong(txid, payload[49..]);
                break;
            case MsgFindNode:
                await HandleFindNodeAsync(remote, txid, payload[49..]);
                break;
            case MsgNodes:
                HandleNodes(txid, payload[49..]);
                break;
        }
    }

    public async Task FindNodeAsync(byte[] targetNodeId, CancellationToken ct)
    {
        var closest = _table.FindNearest(targetNodeId, Constants.DhtKBucketSize);
        foreach (var node in closest)
        {
            await SendFindNodeAsync(node.Endpoint, targetNodeId, ct);
        }
    }

    /// <summary>
    /// Adds or updates a peer in the routing table (used by PEX discovery).
    /// </summary>
    public void AddOrUpdatePeer(NodeRecord record)
    {
        if (record.NodeId.Any(b => b != 0))
            _table.AddOrUpdate(record);
    }

    public NodeRecord? FindNodeRecord(byte[] nodeId)
    {
        var nearest = _table.FindNearest(nodeId, 1);
        foreach (var n in nearest)
        {
            if (n.NodeId.AsSpan().SequenceEqual(nodeId))
                return n;
        }
        return null;
    }

    public async Task RefreshAsync(CancellationToken ct)
    {
        var all = _table.GetAll();
        foreach (var peer in all.Take(Constants.DhtRefreshPeerLimit))
        {
            if (!peer.IsAlive)
            {
                var responded = await SendPingAsync(peer.Endpoint, ct);
                if (responded == null)
                    _table.MarkFailed(peer.NodeId);
            }
        }
        _table.PurgeStaleEntries();
        _logger.LogDebug("DHT refresh: {Count} peers in table", _table.TotalCount);
    }

    public IReadOnlyList<NodeRecord> GetKnownPeers() => _table.GetAll();

    private async Task HandlePingAsync(IPEndPoint remote, ReadOnlyMemory<byte> txid)
    {
        var response = BuildMessage(MsgPong, txid, _nodeId, Array.Empty<byte>());
        await _transport.SendAsync(remote, response);
    }

    private void HandlePong(ReadOnlyMemory<byte> txid, ReadOnlyMemory<byte> extra)
    {
        lock (_pendingLock)
        {
            if (_pendingRequests.TryGetValue(new Guid(txid.Span), out var tcs))
            {
                _pendingRequests.Remove(new Guid(txid.Span));
                tcs.TrySetResult(extra.ToArray());
            }
        }
    }

    private async Task HandleFindNodeAsync(IPEndPoint remote, ReadOnlyMemory<byte> txid, ReadOnlyMemory<byte> targetNodeId)
    {
        var nearest = _table.FindNearest(targetNodeId.ToArray(), Constants.DhtKBucketSize);
        var payload = SerializeNodeList(nearest);
        var response = BuildMessage(MsgNodes, txid, _nodeId, payload);
        await _transport.SendAsync(remote, response);
    }

    private void HandleNodes(ReadOnlyMemory<byte> txid, ReadOnlyMemory<byte> payload)
    {
        var nodes = DeserializeNodeList(payload);
        foreach (var node in nodes)
            _table.AddOrUpdate(node);

        lock (_pendingLock)
        {
            if (_pendingRequests.TryGetValue(new Guid(txid.Span), out var tcs))
            {
                _pendingRequests.Remove(new Guid(txid.Span));
                tcs.TrySetResult(payload.ToArray());
            }
        }
    }

    private async Task<byte[]?> SendPingAsync(IPEndPoint target, CancellationToken ct)
    {
        var txid = Guid.NewGuid();
        var msg = BuildMessage(MsgPing, txid.ToByteArray(), _nodeId, Array.Empty<byte>());
        var tcs = RegisterPending(txid);
        await _transport.SendAsync(target, msg);

        using var timeoutCts = new CancellationTokenSource(_config.DhtTimeoutMs);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

        try
        {
            return await tcs.Task.WaitAsync(linkedCts.Token);
        }
        catch
        {
            _pendingRequests.Remove(txid);
            return null;
        }
    }

    private async Task SendFindNodeAsync(IPEndPoint target, byte[] targetNodeId, CancellationToken ct)
    {
        var txid = Guid.NewGuid();
        var msg = BuildMessage(MsgFindNode, txid.ToByteArray(), _nodeId, targetNodeId);
        var tcs = RegisterPending(txid);
        await _transport.SendAsync(target, msg);

        using var timeoutCts = new CancellationTokenSource(_config.DhtTimeoutMs);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

        try
        {
            await tcs.Task.WaitAsync(linkedCts.Token);
        }
        catch
        {
            _pendingRequests.Remove(txid);
        }
    }

    private TaskCompletionSource<byte[]> RegisterPending(Guid txid)
    {
        var tcs = new TaskCompletionSource<byte[]>();
        lock (_pendingLock)
            _pendingRequests[txid] = tcs;
        return tcs;
    }

    private static byte[] BuildMessage(byte msgType, ReadOnlyMemory<byte> txid, byte[] senderNodeId, ReadOnlyMemory<byte> payload)
    {
        var result = new byte[1 + 16 + 32 + payload.Length];
        result[0] = msgType;
        txid.CopyTo(result.AsMemory(1));
        senderNodeId.CopyTo(result.AsMemory(17));
        payload.CopyTo(result.AsMemory(49));
        return result;
    }

    private static byte[] SerializeNodeList(IReadOnlyList<NodeRecord> nodes)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write((ushort)nodes.Count);
        foreach (var n in nodes)
        {
            bw.Write(n.NodeId);
            var ipBytes = n.Endpoint.Address.GetAddressBytes();
            if (ipBytes.Length == 4)
            {
                bw.Write(ipBytes);
                bw.Write(new byte[12]);
            }
            else
            {
                bw.Write(ipBytes);
            }
            bw.Write((ushort)n.Endpoint.Port);
        }
        return ms.ToArray();
    }

    private static IReadOnlyList<NodeRecord> DeserializeNodeList(ReadOnlyMemory<byte> data)
    {
        var list = new List<NodeRecord>();
        var span = data.Span;
        if (span.Length < 2) return list;

        var count = BinaryPrimitives.ReadUInt16BigEndian(span);
        var offset = 2;
        const int entrySize = 32 + 16 + 2;

        for (int i = 0; i < count && offset + entrySize <= span.Length; i++)
        {
            var nodeId = span.Slice(offset, 32).ToArray();
            offset += 32;
            var ipBytes = span.Slice(offset, 16).ToArray();
            offset += 16;
            var ip = new IPAddress(ipBytes);
            var port = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(offset, 2));
            offset += 2;
            list.Add(new NodeRecord { NodeId = nodeId, Endpoint = new IPEndPoint(ip, port) });
        }
        return list;
    }
}
