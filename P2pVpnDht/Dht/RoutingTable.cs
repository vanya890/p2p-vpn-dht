using System.Net;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;

namespace P2pVpnDht.Dht;

/// <summary>
/// Таблица маршрутизации Kademlia: 256 XOR-бакетов.
/// Все операции, затрагивающие набор бакетов, синхронизированы одним lock.
/// </summary>
public sealed class RoutingTable
{
    private readonly byte[] _ownNodeId;
    private readonly int _k;
    private readonly KBucket[] _buckets;
    private readonly ILogger? _logger;
    private readonly object _lock = new();

    public RoutingTable(byte[] ownNodeId, int k = Constants.DhtKBucketSize, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(ownNodeId);
        if (ownNodeId.Length != 32)
            throw new ArgumentException("NodeID must be 32 bytes.", nameof(ownNodeId));
        if (k < 1)
            throw new ArgumentOutOfRangeException(nameof(k));

        _ownNodeId = ownNodeId.ToArray();
        _k = k;
        _logger = logger;
        _buckets = new KBucket[256];

        for (var index = 0; index < _buckets.Length; index++)
            _buckets[index] = new KBucket(k, logger);
    }

    public bool AddOrUpdate(NodeRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.NodeId.Length != 32)
            throw new ArgumentException("NodeID must be 32 bytes.", nameof(record));
        if (record.NodeId.AsSpan().SequenceEqual(_ownNodeId))
            return false;

        var bucketIndex = Distance.GetBucketIndex(Distance.Xor(_ownNodeId, record.NodeId));

        lock (_lock)
        {
            var bucket = _buckets[bucketIndex];

            if (bucket.AddOrUpdate(record))
                return true;

            if (bucket.IsStale)
            {
                bucket.PurgeStale();
                if (bucket.AddOrUpdate(record))
                    return true;
            }

            // Preserve the project's existing near-bucket capacity policy, but
            // perform replacement atomically and pass the logger to the new bucket.
            if (bucketIndex < 128 && bucket.Count >= _k)
            {
                var effectiveK = _k + Math.Min(10, (128 - bucketIndex) / 16);
                var expandedBucket = new KBucket(effectiveK, _logger);

                foreach (var existing in bucket.GetRecords())
                    expandedBucket.AddOrUpdate(existing);

                if (expandedBucket.AddOrUpdate(record))
                {
                    _buckets[bucketIndex] = expandedBucket;
                    return true;
                }
            }

            return false;
        }
    }

    public IReadOnlyList<NodeRecord> FindNearest(byte[] targetNodeId, int? count = null)
    {
        ArgumentNullException.ThrowIfNull(targetNodeId);
        if (targetNodeId.Length != 32)
            throw new ArgumentException("Target NodeID must be 32 bytes.", nameof(targetNodeId));

        var requestedCount = count ?? _k;
        if (requestedCount < 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (requestedCount == 0)
            return Array.Empty<NodeRecord>();

        NodeRecord[] snapshot;
        lock (_lock)
        {
            snapshot = _buckets
                .SelectMany(bucket => bucket.GetRecords())
                .ToArray();
        }

        return snapshot
            .Select(record => new
            {
                Record = record,
                Distance = Distance.Xor(targetNodeId, record.NodeId)
            })
            .OrderBy(item => item.Distance, ByteArrayComparer.Instance)
            .Take(requestedCount)
            .Select(item => item.Record)
            .ToArray();
    }

    public IReadOnlyList<NodeRecord> GetAll()
    {
        lock (_lock)
        {
            return _buckets
                .SelectMany(bucket => bucket.GetRecords())
                .ToArray();
        }
    }

    public void MarkFailed(byte[] nodeId)
    {
        ArgumentNullException.ThrowIfNull(nodeId);
        if (nodeId.Length != 32)
            return;

        var bucketIndex = Distance.GetBucketIndex(Distance.Xor(_ownNodeId, nodeId));
        lock (_lock)
            _buckets[bucketIndex].MarkFailed(nodeId);
    }

    /// <summary>
    /// Removes any zero-NodeId bootstrap placeholder at the supplied endpoint.
    /// </summary>
    public void RemoveZeroIdAtEndpoint(IPEndPoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        lock (_lock)
        {
            foreach (var bucket in _buckets)
                bucket.RemoveZeroIdAtEndpoint(endpoint);
        }
    }

    public bool HasRecordAtEndpoint(IPEndPoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        lock (_lock)
            return _buckets.Any(bucket => bucket.HasRecordAtEndpoint(endpoint));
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
            lock (_lock)
                return _buckets.Sum(bucket => bucket.Count);
        }
    }

    private sealed class ByteArrayComparer : IComparer<byte[]>
    {
        public static ByteArrayComparer Instance { get; } = new();

        public int Compare(byte[]? left, byte[]? right)
        {
            if (ReferenceEquals(left, right))
                return 0;
            if (left is null)
                return -1;
            if (right is null)
                return 1;

            return Distance.Compare(left, right);
        }
    }
}
