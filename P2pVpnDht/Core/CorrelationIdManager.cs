using System;
using System.Collections.Concurrent;
using System.Threading;

namespace P2pVpnDht.Core;

public static class CorrelationIdManager
{
    private static readonly AsyncLocal<string?> _correlationId = new();

    public static string GetCurrentCorrelationId()
    {
        var id = _correlationId.Value;
        if (string.IsNullOrEmpty(id))
        {
            id = GenerateCorrelationId();
            _correlationId.Value = id;
        }
        return id;
    }

    public static void SetCorrelationId(string correlationId)
    {
        _correlationId.Value = correlationId;
    }

    public static IDisposable BeginScope(string? correlationId = null)
    {
        var previous = _correlationId.Value;
        _correlationId.Value = correlationId ?? GenerateCorrelationId();
        return new CorrelationIdScope(previous);
    }

    private static string GenerateCorrelationId()
    {
        return Guid.NewGuid().ToString("N")[..16];
    }

    private readonly struct CorrelationIdScope : IDisposable
    {
        private readonly string? _previous;

        public CorrelationIdScope(string? previous)
        {
            _previous = previous;
        }

        public void Dispose()
        {
            _correlationId.Value = _previous;
        }
    }
}
