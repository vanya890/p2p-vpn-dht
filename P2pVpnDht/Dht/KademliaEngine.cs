using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.IO;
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
    private readonly byte[] _networkId;
    private readonly UdpTransport _transport;
    private readonly Config _config;
    private readonly ILogger _logger;
    private readonly RoutingTable _table;
    private readonly Dictionary<ulong, TaskCompletionSource<byte[]>> _pendingRequests = new();
    private readonly object _pendingLock = new();
    private long _txIdCounter = 0;
    private readonly RateLimiter _peerRateLimiter;

    private const byte MsgPing = 0x01;
    private const byte MsgPong = 0x02;
    private const byte MsgFindNode = 0x03;
    private const byte MsgNodes = 0x04;

    private const int MaxMessagesPerPeerPerSecond = 100;
    private const int NetworkIdLength = 32;
    private const int InnerHeaderLength = 1 + 16 + 32 + NetworkIdLength;

    public KademliaEngine(byte[] nodeId, byte[] networkId, UdpTransport transport, Config config, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(nodeId);
        ArgumentNullException.ThrowIfNull(networkId);
        if (nodeId.Length != 32)
            throw new ArgumentException("NodeID must be exactly 32 bytes.", nameof(nodeId));
        if (networkId.Length != NetworkIdLength || networkId.All(value => value == 0))
            throw new ArgumentException("NetworkId must be a non-zero 32-byte SHA-256 digest.", nameof(networkId));

        _nodeId = nodeId.ToArray();
        _networkId = networkId.ToArray();
        _transport = transport;
        _config = config;
        _logger = logger;
        _table = new RoutingTable(nodeId, Constants.DhtKBucketSize, logger);
        _peerRateLimiter = new RateLimiter(MaxMessagesPerPeerPerSecond, windowMs: 1000, cleanupIntervalMs: 60000);
    }

    public int PeerCount => _table.TotalCount;

    public async Task BootstrapAsync(IPEndPoint bootstrap, CancellationToken ct)
    {
        // Store with zero NodeId for DHT routing — will be updated when real NodeId arrives
        var record = new NodeRecord { NodeId = new byte[32], Endpoint = bootstrap };
        _table.AddOrUpdate(record);

        byte[]? pong;
        try
        {
            pong = await SendPingAsync(bootstrap, ct);
        }
        catch
        {
            _table.RemoveZeroIdAtEndpoint(bootstrap);
            throw;
        }

        if (pong != null)
        {
            _logger.LogInformation("Bootstrap peer responded: {Peer}", bootstrap);
            await SendFindNodeAsync(bootstrap, _nodeId, ct);
        }
        else
        {
            // A peer from another NetworkId deliberately ignores this PING.
            _table.RemoveZeroIdAtEndpoint(bootstrap);
        }
    }

    private bool IsPeerRateLimited(IPEndPoint remote)
    {
        return _peerRateLimiter.IsLimited(remote.ToString());
    }

    public async Task HandleMessageAsync(IPEndPoint remote, byte[] payload)
    {
        if (payload.Length < InnerHeaderLength)
            return;

        // A public partition identifier, not an authentication credential.
        // Reject foreign networks before learning their sender identity.
        if (!CryptographicOperations.FixedTimeEquals(payload.AsSpan(49, NetworkIdLength), _networkId))
        {
            _logger.LogDebug("Ignored DHT message from another network at {Remote}", remote);
            return;
        }

        if (IsPeerRateLimited(remote))
        {
            _logger.LogDebug("Rate limited peer {Peer}", remote);
            return;
        }

        var msgType = payload[0];
        var txid = new ArraySegment<byte>(payload, 1, 16);
        var senderNodeId = new ArraySegment<byte>(payload, 17, 32);

        var hasRealId = senderNodeId.Any(b => b != 0);

#if DEBUG
        if (Environment.GetEnvironmentVariable("P2PVPN_DHT_DEBUG") == "1")
        {
            var isZero = senderNodeId.All(b => b == 0);
            if (isZero || remote.ToString().Contains("192.168"))
                _logger.LogDebug("DHT recv from {Remote} type={MessageType} sender={NodeId}", remote, msgType, Convert.ToHexString(senderNodeId));
        }
#endif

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
                HandlePong(txid, payload[InnerHeaderLength..]);
                break;
            case MsgFindNode:
                await HandleFindNodeAsync(remote, txid, payload[InnerHeaderLength..]);
                break;
            case MsgNodes:
                HandleNodes(txid, payload[InnerHeaderLength..]);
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
        var count = Math.Min(all.Count, Constants.DhtRefreshPeerLimit);
        
        foreach (var peer in all.Take(count))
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
            var key = BinaryPrimitives.ReadUInt64BigEndian(txid.Span);
            if (_pendingRequests.TryGetValue(key, out var tcs))
            {
                _pendingRequests.Remove(key);
                tcs.TrySetResult(extra.ToArray());
            }
        }
    }

    private async Task HandleFindNodeAsync(IPEndPoint remote, ReadOnlyMemory<byte> txid, ReadOnlyMemory<byte> targetNodeId)
    {
        var nearest = _table.FindNearest(targetNodeId.ToArray(), Constants.DhtKBucketSize);
        var payload = DhtWireCodec.SerializeNodeList(nearest);
        var response = BuildMessage(MsgNodes, txid, _nodeId, payload);
        await _transport.SendAsync(remote, response);
    }

    private void HandleNodes(ReadOnlyMemory<byte> txid, ReadOnlyMemory<byte> payload)
    {
        if (!DhtWireCodec.TryDeserializeNodeList(payload.Span, out var nodes))
        {
            _logger.LogWarning("Rejected malformed DHT NODES payload from {Peer}", "remote");
            return;
        }

        foreach (var node in nodes)
            _table.AddOrUpdate(node);

        lock (_pendingLock)
        {
            var key = BinaryPrimitives.ReadUInt64BigEndian(txid.Span);
            if (_pendingRequests.TryGetValue(key, out var tcs))
            {
                _pendingRequests.Remove(key);
                tcs.TrySetResult(payload.ToArray());
            }
        }
    }

    private async Task<byte[]?> SendPingAsync(IPEndPoint target, CancellationToken ct)
    {
        var txid = GenerateTransactionId();
        var msg = BuildMessage(MsgPing, txid, _nodeId, Array.Empty<byte>());
        var tcs = RegisterPending(txid);

        try
        {
            await _transport.SendAsync(target, msg, ct);

            using var timeoutCts = new CancellationTokenSource(_config.DhtTimeoutMs);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
            return await tcs.Task.WaitAsync(linkedCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            RemovePending(txid, tcs);
        }
    }

    private async Task SendFindNodeAsync(IPEndPoint target, byte[] targetNodeId, CancellationToken ct)
    {
        var txid = GenerateTransactionId();
        var msg = BuildMessage(MsgFindNode, txid, _nodeId, targetNodeId);
        var tcs = RegisterPending(txid);

        try
        {
            await _transport.SendAsync(target, msg, ct);

            using var timeoutCts = new CancellationTokenSource(_config.DhtTimeoutMs);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
            await tcs.Task.WaitAsync(linkedCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // A timed-out lookup is not fatal; the routing table remains available.
        }
        finally
        {
            RemovePending(txid, tcs);
        }
    }

    private byte[] GenerateTransactionId()
    {
        var id = Interlocked.Increment(ref _txIdCounter);
        var bytes = new byte[16];
        BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(0, 8), id);
        BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(8), id);
        return bytes;
    }

    private TaskCompletionSource<byte[]> RegisterPending(byte[] txid)
    {
        var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_pendingLock)
        {
            var key = BinaryPrimitives.ReadUInt64BigEndian(txid.AsSpan(0, 8));
            _pendingRequests[key] = tcs;
        }
        return tcs;
    }

    private void RemovePending(byte[] txid, TaskCompletionSource<byte[]> expected)
    {
        var key = BinaryPrimitives.ReadUInt64BigEndian(txid.AsSpan(0, 8));
        lock (_pendingLock)
        {
            if (_pendingRequests.TryGetValue(key, out var current) && ReferenceEquals(current, expected))
                _pendingRequests.Remove(key);
        }
    }

    private byte[] BuildMessage(byte msgType, ReadOnlyMemory<byte> txid, byte[] senderNodeId, ReadOnlyMemory<byte> payload)
    {
        // [outer type][operation][txid][sender NodeID][NetworkId][payload].
        var result = new byte[1 + InnerHeaderLength + payload.Length];
        result[0] = Constants.MsgDht;
        result[1] = msgType;
        txid.CopyTo(result.AsMemory(2));
        senderNodeId.CopyTo(result.AsMemory(18));
        _networkId.CopyTo(result.AsMemory(50));
        payload.CopyTo(result.AsMemory(50 + NetworkIdLength));
        return result;
    }
}
