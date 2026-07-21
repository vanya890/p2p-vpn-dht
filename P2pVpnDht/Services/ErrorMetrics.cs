using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;

namespace P2pVpnDht.Services;

public class ErrorMetrics
{
    private readonly ILogger<ErrorMetrics> _logger;
    private readonly ConcurrentDictionary<string, ErrorMetric> _componentMetrics = new();
    private readonly ConcurrentDictionary<string, int> _errorPatternCounts = new();
    private readonly object _lock = new();
    private readonly Func<string, object, Task>? _broadcastMetricsAsync;
    private int _lastMetricCount = 0;

    public ErrorMetrics(ILogger<ErrorMetrics> logger, Func<string, object, Task>? broadcastMetricsAsync = null)
    {
        _logger = logger;
        _broadcastMetricsAsync = broadcastMetricsAsync;
    }

    public void RecordError(string component, string operation, Exception ex, ErrorSeverity severity)
    {
        var key = $"{component}.{operation}";
        
        _componentMetrics.AddOrUpdate(key,
            _ => new ErrorMetric
            {
                Component = component,
                Operation = operation,
                TotalErrors = 1,
                LastError = DateTime.UtcNow,
                Severity = severity
            },
            (_, metric) =>
            {
                metric.TotalErrors++;
                metric.LastError = DateTime.UtcNow;
                if (severity > metric.Severity)
                    metric.Severity = severity;
                return metric;
            });

        _errorPatternCounts.AddOrUpdate($"{component}:{ex.GetType().Name}",
            _ => 1,
            (_, count) => count + 1);

        CheckErrorRateSpike(component);
        ReportMetricsIfChanged();
    }

    private void CheckErrorRateSpike(string component)
    {
        var metric = _componentMetrics.GetValueOrDefault($"{component}.Unknown") ?? 
                     _componentMetrics.GetValueOrDefault(component + ".Unknown");

        if (metric != null && metric.TotalErrors > 10)
        {
            var recentErrors = GetErrorsInLastMinute(component);
            
            if (recentErrors > 5)
            {
                _logger.LogWarning("Error rate spike detected in {Component}: {Count} errors in last minute", 
                    component, recentErrors);
                
                _ = ReportMetricsAsync(new
                {
                    type = "error_spike",
                    component,
                    errorCount = recentErrors,
                    timestamp = DateTime.UtcNow.ToString("o")
                });
            }
        }
    }

    private int GetErrorsInLastMinute(string component)
    {
        var now = DateTime.UtcNow;
        var count = 0;

        foreach (var key in _componentMetrics.Keys)
        {
            if (key.StartsWith(component))
            {
                if (_componentMetrics.TryGetValue(key, out var metric))
                {
                    if (now - metric.LastError < TimeSpan.FromMinutes(1))
                        count++;
                }
            }
        }

        return count;
    }

    private void ReportMetricsIfChanged()
    {
        var totalMetrics = _componentMetrics.Count + _errorPatternCounts.Count;
        
        if (totalMetrics != _lastMetricCount)
        {
            _lastMetricCount = totalMetrics;
            _ = ReportMetricsAsync(GetMetricsSnapshot());
        }
    }

    private object GetMetricsSnapshot()
    {
        return new
        {
            totalErrors = _componentMetrics.Values.Sum(m => m.TotalErrors),
            components = _componentMetrics.Values.Select(m => new
            {
                m.Component,
                m.Operation,
                m.TotalErrors,
                m.LastError,
                m.Severity
            }).ToList(),
            errorPatterns = _errorPatternCounts.Take(10).ToDictionary(kvp => kvp.Key, kvp => kvp.Value)
        };
    }

    private async Task ReportMetricsAsync(object metrics)
    {
        try
        {
            if (_broadcastMetricsAsync != null)
            {
                await _broadcastMetricsAsync("error_metrics", metrics);
            }
        }
        catch
        {
        }
    }

    public Dictionary<string, int> GetErrorRates()
    {
        return _componentMetrics.ToDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value.TotalErrors);
    }

    public List<string> GetErrorPatterns(int topN = 10)
    {
        return _errorPatternCounts
            .OrderByDescending(kvp => kvp.Value)
            .Take(topN)
            .Select(kvp => $"{kvp.Key}: {kvp.Value} occurrences")
            .ToList();
    }

    public void Reset()
    {
        _componentMetrics.Clear();
        _errorPatternCounts.Clear();
        _lastMetricCount = 0;
    }

    public class ErrorMetric
    {
        public string Component { get; set; } = "";
        public string Operation { get; set; } = "";
        public int TotalErrors { get; set; }
        public DateTime LastError { get; set; }
        public ErrorSeverity Severity { get; set; }
    }
}
