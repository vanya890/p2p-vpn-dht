using System.Collections.Concurrent;
using System.Diagnostics;

namespace P2pVpnDht.Core;

/// <summary>
/// Thread-safe rate limiter per key (e.g. per IP address).
/// </summary>
public sealed class RateLimiter : IDisposable
{
    private readonly struct RateLimitEntry
    {
        public int Count { get; init; }
        public long WindowStartMs { get; init; }
    }

    private readonly ConcurrentDictionary<string, RateLimitEntry> _buckets = new();
    private readonly int _maxRequests;
    private readonly int _windowMs;
    private readonly int _cleanupIntervalMs;
    private readonly object _lock = new();
    private bool _disposed;

    private readonly struct RateLimitEntry
    {
        public int Count { get; init; }
        public long WindowStartMs { get; init; }
    }

    public RateLimiter(int maxRequestsPerWindow = 100, int windowMs = 1000, int cleanupIntervalMs = 60000)
    {
        _maxRequests = maxRequestsPerWindow;
        _windowMs = windowMs;
        _cleanupIntervalMs = cleanupIntervalMs;
        _ = Task.Run(CleanupLoopAsync);
    }

    private async Task CleanupLoopAsync()
    {
        while (!_disposed)
        {
            try
            {
                var now = Environment.TickCount64;
                var stale = _buckets.Where(kv => now - kv.Value.WindowStartMs > _windowMs * 2)
                                   .Select(kv => kv.Key).ToList();
                foreach (var key in stale)
                    _buckets.TryRemove(key, out _);
                await Task.Delay(_cleanupIntervalMs);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error in rate limiter cleanup loop");
            }
        }
    }

    /// <summary>
    /// Returns true if the key is rate-limited (should be dropped).
    /// </summary>
    public bool IsLimited(string key)
    {
        var now = Environment.TickCount64;
        var entry = _buckets.AddOrUpdate(key,
            _ => new RateLimitEntry { Count = 1, WindowStartMs = now },
            (_, existing) =>
            {
                if (now - existing.WindowStartMs > _windowMs)
                    return new RateLimitEntry { Count = 1, WindowStartMs = now };
                if (existing.Count >= _maxRequests)
                    return existing;
                return new RateLimitEntry { Count = existing.Count + 1, WindowStartMs = existing.WindowStartMs };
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

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
    }
}
