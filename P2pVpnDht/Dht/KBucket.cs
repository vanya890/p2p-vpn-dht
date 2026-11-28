using System.Net;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;

namespace P2pVpnDht.Dht;

/// <summary>
/// K-bucket: хранит до K записей об узлах с одинаковым префиксом расстояния.
/// </summary>
public sealed class KBucket
{
    private readonly int _k;
    private readonly LinkedList<NodeRecord> _records = new();
    private readonly object _lock = new();
    private readonly ILogger _logger;

    public DateTime CreatedAt { get; } = DateTime.UtcNow;
    public DateTime LastRefreshed { get; private set; } = DateTime.UtcNow;

    public KBucket(int k = Constants.DhtKBucketSize, ILogger? logger = null)
    {
        _k = k;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<KBucket>.Instance;
    }

    public bool AddOrUpdate(NodeRecord record)
    {
        lock (_lock)
        {
            // Match by NodeId OR endpoint so a later PONG/PING that carries the
            // real NodeId (or a different source interface) updates the same slot
            // instead of creating a duplicate. Without this, a bootstrap record
            // stored with a zero NodeId would never be promoted to the real one,
            // and the connection-maintenance loop would skip it forever.
            var existing = FindCore(record.NodeId)
                ?? FindByEndpoint(record.Endpoint);
            if (existing != null)
            {
                _records.Remove(existing);
                _records.AddLast(record with { LastSeen = DateTime.UtcNow, LastResponded = record.LastResponded, FailedPings = 0 });
                LastRefreshed = DateTime.UtcNow;
                return true;
            }

            if (_records.Count < _k)
            {
                _records.AddLast(record);
                LastRefreshed = DateTime.UtcNow;
                return true;
            }

            var lrs = _records.First;
            if (lrs != null && !lrs.Value.IsAlive)
            {
                _records.RemoveFirst();
                _records.AddLast(record);
                LastRefreshed = DateTime.UtcNow;
                return true;
            }

            return false;
        }
    }

    private NodeRecord? FindByEndpoint(IPEndPoint endpoint)
    {
        lock (_lock)
        {
            foreach (var r in _records)
                if (r.Endpoint.Address.Equals(endpoint.Address) && r.Endpoint.Port == endpoint.Port)
                    return r;
        }
        return null;
    }

    public void RemoveZeroIdAtEndpoint(IPEndPoint endpoint)
    {
        lock (_lock)
        {
            var match = _records.FirstOrDefault(r =>
                r.Endpoint.Address.Equals(endpoint.Address) && r.Endpoint.Port == endpoint.Port && r.NodeId.All(b => b == 0));
            if (match != null)
            {
#if DEBUG
                if (Environment.GetEnvironmentVariable("P2PVPN_DHT_DEBUG") == "1")
                    _logger.LogDebug("KBucket RemoveZeroIdAtEndpoint removed {NodeId}@{Endpoint}", Convert.ToHexString(match.NodeId)[..8], match.Endpoint);
#endif
                _records.Remove(match);
            }
        }
    }

    public bool HasRecordAtEndpoint(IPEndPoint endpoint)
    {
        lock (_lock)
            return _records.Any(r => r.Endpoint.Equals(endpoint));
    }

    public NodeRecord? Find(byte[] nodeId)
    {
        lock (_lock)
            return FindCore(nodeId);
    }

    private NodeRecord? FindCore(byte[] nodeId)
    {
        foreach (var r in _records)
            if (r.NodeId.AsSpan().SequenceEqual(nodeId))
                return r;
        return null;
    }

    public IReadOnlyList<NodeRecord> GetRecords()
    {
        lock (_lock)
            return _records.OrderByDescending(r => r.LastResponded).ToList();
    }

    public void MarkFailed(byte[] nodeId)
    {
        lock (_lock)
        {
            var existing = FindCore(nodeId);
            if (existing != null)
            {
                _records.Remove(existing);
                _records.AddLast(existing with { FailedPings = existing.FailedPings + 1 });
            }
        }
    }

    public int PurgeStale()
    {
        lock (_lock)
        {
            var toRemove = new List<LinkedListNode<NodeRecord>>();
            var current = _records.First;
            while (current != null)
            {
                if (!current.Value.IsAlive && current.Value.FailedPings >= 3)
                    toRemove.Add(current);
                current = current.Next;
            }
            foreach (var node in toRemove)
                _records.Remove(node);
            return toRemove.Count;
        }
    }

    public int Count { get { lock (_lock) return _records.Count; } }

    public bool IsStale => (DateTime.UtcNow - LastRefreshed).TotalMinutes > 30;
}
