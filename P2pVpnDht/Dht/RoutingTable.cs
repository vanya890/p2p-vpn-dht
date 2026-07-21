using System.Net;
using P2pVpnDht.Core;

namespace P2pVpnDht.Dht;

/// <summary>
/// Таблица маршрутизации Kademlia: 256 бакетов.
/// </summary>
public sealed class RoutingTable
{
    private readonly byte[] _ownNodeId;
    private readonly int _k;
    private readonly KBucket[] _buckets;
    private readonly object _lock = new();

    public RoutingTable(byte[] ownNodeId, int k = Constants.DhtKBucketSize)
    {
        if (ownNodeId.Length != 32)
            throw new ArgumentException("NodeID must be 32 bytes");
        _ownNodeId = ownNodeId;
        _k = k;
        _buckets = new KBucket[256];
        for (int i = 0; i < 256; i++)
            _buckets[i] = new KBucket(k);
    }

    public bool AddOrUpdate(NodeRecord record)
    {
        if (record.NodeId.AsSpan().SequenceEqual(_ownNodeId)) return false;
        var distance = Distance.Xor(_ownNodeId, record.NodeId);
        var bucketIndex = Distance.GetBucketIndex(distance);

        if (_buckets[bucketIndex].AddOrUpdate(record))
            return true;

        if (_buckets[bucketIndex].IsStale)
        {
            lock (_lock)
            {
                _buckets[bucketIndex].PurgeStale();
            }
            return _buckets[bucketIndex].AddOrUpdate(record);
        }

        if (bucketIndex < 128 && _buckets[bucketIndex].Count >= _k)
        {
            var effectiveK = _k + Math.Min(10, (128 - bucketIndex) / 16);
            var expandedBucket = new KBucket(effectiveK);
            foreach (var r in _buckets[bucketIndex].GetRecords())
                expandedBucket.AddOrUpdate(r);
            if (expandedBucket.AddOrUpdate(record))
            {
                lock (_lock)
                {
                    _buckets[bucketIndex] = expandedBucket;
                }
                return true;
            }
        }

        return false;
    }

    public IReadOnlyList<NodeRecord> FindNearest(byte[] targetNodeId, int? count = null)
    {
        count ??= _k;
        var all = new List<NodeRecord>();
        lock (_lock)
            foreach (var bucket in _buckets)
                all.AddRange(bucket.GetRecords());

        var entries = new List<(NodeRecord Record, byte[] Distance)>(all.Count);
        foreach (var node in all)
        {
            var dist = new byte[32];
            Distance.Xor(targetNodeId, node.NodeId, dist);
            entries.Add((node, dist));
        }

        entries.Sort((a, b) => Distance.Compare(a.Distance, b.Distance));

        var result = new List<NodeRecord>(count.Value);
        for (int i = 0; i < Math.Min(count.Value, entries.Count); i++)
            result.Add(entries[i].Record);
        return result;
    }

    public IReadOnlyList<NodeRecord> GetAll()
    {
        var all = new List<NodeRecord>();
        lock (_lock)
            foreach (var bucket in _buckets)
                all.AddRange(bucket.GetRecords());
        return all;
    }

    public void MarkFailed(byte[] nodeId)
    {
        var distance = Distance.Xor(_ownNodeId, nodeId);
        var bucketIndex = Distance.GetBucketIndex(distance);
        _buckets[bucketIndex].MarkFailed(nodeId);
    }

    /// <summary>
    /// Removes any record stored with a zero (unknown) NodeId at the given
    /// endpoint. Used when a peer later reveals its real NodeId so we don't keep
    /// a stale placeholder that connection maintenance would skip.
    /// </summary>
    public void RemoveZeroIdAtEndpoint(IPEndPoint endpoint)
    {
        lock (_lock)
        {
            foreach (var bucket in _buckets)
                bucket.RemoveZeroIdAtEndpoint(endpoint);
        }
    }

    /// <summary>
    /// Returns true if any record (real or zero NodeId) exists for the endpoint.
    /// </summary>
    public bool HasRecordAtEndpoint(IPEndPoint endpoint)
    {
        lock (_lock)
        {
            foreach (var bucket in _buckets)
                if (bucket.HasRecordAtEndpoint(endpoint))
                    return true;
            return false;
        }
    }

    public void PurgeStaleEntries()
    {
        lock (_lock)
        {
            foreach (var bucket in _buckets)
                bucket.PurgeStale();
        }
    }

    public int TotalCount
    {
        get
        {
            int sum = 0;
            lock (_lock)
                foreach (var b in _buckets) sum += b.Count;
            return sum;
        }
    }
}
