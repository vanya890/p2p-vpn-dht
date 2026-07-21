using System.Net;

namespace P2pVpnDht.Core;

public sealed class PeerConnection : IDisposable
{
    private DateTime _lastActivity;
    private long _lastPingSendMs;
    private readonly object _qosLock = new();
    private readonly Queue<long> _latencyHistory = new(20);
    private int _pingsSent;
    private int _pongsReceived;

    public Dht.NodeRecord Record { get; }
    public string VirtualIp { get; }
    public string EndpointKey { get; }
    public DateTime ConnectedAt { get; }
    public DateTime LastActivity
    {
        get => _lastActivity;
        set => _lastActivity = value;
    }
    public bool IsAlive => (DateTime.UtcNow - _lastActivity).TotalMinutes < Constants.PeerAliveTimeoutMinutes;

    public long LastLatencyMs { get; private set; }
    public double JitterMs { get; private set; }
    public double PacketLossPercent { get; private set; }
    public int HandshakeRetries { get; set; }
    public int MaxHandshakeRetries { get; set; } = 5;

    public PeerConnection(Dht.NodeRecord record, string virtualIp)
    {
        Record = record;
        VirtualIp = virtualIp;
        EndpointKey = record.Endpoint.ToString();
        ConnectedAt = DateTime.UtcNow;
        _lastActivity = DateTime.UtcNow;
    }

    public void RecordPingSent()
    {
        Interlocked.Exchange(ref _lastPingSendMs, Environment.TickCount64);
        Interlocked.Increment(ref _pingsSent);
    }

    public void RecordPongReceived()
    {
        var latency = Environment.TickCount64 - Interlocked.Read(ref _lastPingSendMs);
        if (latency <= 0 || latency > 30000) return;
        Interlocked.Increment(ref _pongsReceived);

        lock (_qosLock)
        {
            _latencyHistory.Enqueue(latency);
            if (_latencyHistory.Count > 20) _latencyHistory.Dequeue();

            LastLatencyMs = latency;
            JitterMs = _latencyHistory.Count >= 2
                ? CalculateJitter()
                : 0;

            var totalPings = Volatile.Read(ref _pingsSent);
            var received = Volatile.Read(ref _pongsReceived);
            PacketLossPercent = totalPings > 0
                ? Math.Round((1.0 - (double)received / totalPings) * 100, 1)
                : 0;
        }
    }

    private double CalculateJitter()
    {
        if (_latencyHistory.Count < 2) return 0;
        var values = _latencyHistory.ToArray();
        var avg = values.Average();
        var sumSqDiff = values.Sum(v => (v - avg) * (v - avg));
        return Math.Round(Math.Sqrt(sumSqDiff / values.Length), 1);
    }

    public override string ToString() => _cachedToString ??= FormatToString();

    private string FormatToString()
    {
        return $"{Convert.ToHexString(Record.NodeId)[..8]}... @ {Record.Endpoint} -> {VirtualIp}";
    }

    private string? _cachedToString;

    public void Dispose() { }
}
