using System.Net;
using Microsoft.Extensions.Logging;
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

    public RoutingTable(byte[] ownNodeId, int k = Constants.DhtKBucketSize, ILogger? logger = null)
    {
        if (ownNodeId.Length != 32)
            throw new ArgumentException("NodeID must be 32 bytes");
        _ownNodeId = ownNodeId;
        _k = k;
        _buckets = new KBucket[256];
        for (int i = 0; i < 256; i++)
            _buckets[i] = new KBucket(k, logger);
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

    private readonly NodeRecord[] _findNearestBuffer = new NodeRecord[Constants.DhtKBucketSize * 256];

    public IReadOnlyList<NodeRecord> FindNearest(byte[] targetNodeId, int? count = null)
    {
        count ??= _k;
        int actualCount = 0;

        lock (_lock)
        {
            foreach (var bucket in _buckets)
            {
                foreach (var record in bucket.GetRecords())
                {
                    if (actualCount >= _findNearestBuffer.Length) break;
                    _findNearestBuffer[actualCount++] = record;
                }
            }
        }

        Span<byte> distanceBuffer1 = stackalloc byte[32];
        Span<byte> distanceBuffer2 = stackalloc byte[32];
        Span<byte> distanceBuffer3 = stackalloc byte[32];
        Span<byte> distanceBuffer4 = stackalloc byte[32];
        
        for (int i = 0; i < actualCount; i++)
        {
            Distance.Xor(targetNodeId, _findNearestBuffer[i].NodeId, distanceBuffer1.Slice(0, 32));
        }
        
        NodeRecord[] recordsArray = new NodeRecord[actualCount];
        Array.Copy(_findNearestBuffer, recordsArray, actualCount);
        
        for (int i = 0; i < actualCount; i++)
        {
            Distance.Xor(targetNodeId, recordsArray[i].NodeId, distanceBuffer1.Slice(0, 32));
            recordsArray[i] = recordsArray[i] with { NodeId = distanceBuffer1.Slice(0, 32).ToArray() };
        }
        
        for (int i = 0; i < actualCount; i++)
        {
            recordsArray[i] = recordsArray[i] with { NodeId = Distance.Xor(targetNodeId, recordsArray[i].NodeId) };
        }
        
        Array.Sort(recordsArray, 0, actualCount, Comparer<NodeRecord>.Create((a, b) =>
        {
            for (int i = 0; i < a.NodeId.Length; i++)
            {
                if (a.NodeId[i] != b.NodeId[i])
                    return a.NodeId[i].CompareTo(b.NodeId[i]);
            }
            return 0;
        }));
        
        for (int i = 0; i < actualCount; i++)
        {
            _findNearestBuffer[i] = recordsArray[i] with { NodeId = recordsArray[i].NodeId };
        }

        return new ArraySegment<NodeRecord>(_findNearestBuffer, 0, Math.Min(count.Value, actualCount));
    }

    public IReadOnlyList<NodeRecord> GetAll()
    {
        lock (_lock)
        {
            int total = 0;
            foreach (var bucket in _buckets)
                total += bucket.Count;

            var all = new NodeRecord[total];
            int idx = 0;

            foreach (var bucket in _buckets)
            {
                foreach (var record in bucket.GetRecords())
                {
                    if (idx >= all.Length) break;
                    all[idx++] = record;
                }
            }

            return new ArraySegment<NodeRecord>(all, 0, total);
        }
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
