using System.Collections.Concurrent;

namespace P2pVpnDht.Core;

/// <summary>
/// Thread-safe rate limiter per key (e.g. per IP address).
/// </summary>
public sealed class RateLimiter
{
    private readonly ConcurrentDictionary<string, (int Count, long WindowStartMs)> _buckets = new();
    private readonly int _maxRequests;
    private readonly int _windowMs;

    public RateLimiter(int maxRequestsPerWindow = 100, int windowMs = 1000)
    {
        _maxRequests = maxRequestsPerWindow;
        _windowMs = windowMs;
    }

    /// <summary>
    /// Returns true if the key is rate-limited (should be dropped).
    /// </summary>
    public bool IsLimited(string key)
    {
        var now = Environment.TickCount64;
        var entry = _buckets.AddOrUpdate(key,
            _ => (1, now),
            (_, existing) =>
            {
                if (now - existing.WindowStartMs > _windowMs)
                    return (1, now);
                return (existing.Count + 1, existing.WindowStartMs);
            });

        return entry.Count > _maxRequests;
    }

    public void Reset(string key)
    {
        _buckets.TryRemove(key, out _);
    }

    public int GetCount(string key)
    {
        return _buckets.TryGetValue(key, out var entry) ? entry.Count : 0;
    }
}
