namespace P2pVpnDht.Dht;

/// <summary>
/// K-bucket: хранит до K записей об узлах с одинаковым префиксом расстояния.
/// </summary>
public sealed class KBucket
{
    private readonly int _k;
    private readonly LinkedList<NodeRecord> _records = new();
    private readonly object _lock = new();

    public KBucket(int k = 20) => _k = k;

    public bool AddOrUpdate(NodeRecord record)
    {
        lock (_lock)
        {
            var existing = Find(record.NodeId);
            if (existing != null)
            {
                _records.Remove(existing);
                _records.AddLast(record with { LastSeen = DateTime.UtcNow, LastResponded = record.LastResponded, FailedPings = 0 });
                return true;
            }

            if (_records.Count < _k)
            {
                _records.AddLast(record);
                return true;
            }

            var lrs = _records.First;
            if (lrs != null && !lrs.Value.IsAlive)
            {
                _records.RemoveFirst();
                _records.AddLast(record);
                return true;
            }

            return false;
        }
    }

    public NodeRecord? Find(byte[] nodeId)
    {
        lock (_lock)
        {
            foreach (var r in _records)
                if (r.NodeId.AsSpan().SequenceEqual(nodeId))
                    return r;
            return null;
        }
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
            var existing = Find(nodeId);
            if (existing != null)
            {
                _records.Remove(existing);
                _records.AddLast(existing with { FailedPings = existing.FailedPings + 1 });
            }
        }
    }

    public int Count { get { lock (_lock) return _records.Count; } }
}
