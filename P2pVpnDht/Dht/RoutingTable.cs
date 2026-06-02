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

    public RoutingTable(byte[] ownNodeId, int k = 20)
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
        return _buckets[bucketIndex].AddOrUpdate(record);
    }

    public IReadOnlyList<NodeRecord> FindNearest(byte[] targetNodeId, int? count = null)
    {
        count ??= _k;
        var all = new List<NodeRecord>();
        lock (_lock)
            foreach (var bucket in _buckets)
                all.AddRange(bucket.GetRecords());

        all.Sort((a, b) =>
        {
            var da = Distance.Xor(targetNodeId, a.NodeId);
            var db = Distance.Xor(targetNodeId, b.NodeId);
            return Distance.Compare(da, db);
        });

        return all.Take(count.Value).ToList();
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
