using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;

namespace P2pVpnDht.Services;

public enum ErrorSeverity
{
    Warning = 0,
    Error = 1,
    Critical = 2
}

public static class ErrorSeverityExtensions
{
    public static string ToUserFacingString(this ErrorSeverity severity)
    {
        return severity switch
        {
            ErrorSeverity.Warning => "Warning",
            ErrorSeverity.Error => "Error",
            ErrorSeverity.Critical => "Critical",
            _ => "Unknown"
        };
    }
}

public class ErrorContext
{
    public string Component { get; set; } = "";
    public string Operation { get; set; } = "";
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public string CorrelationId { get; set; } = "";
    public string? AdditionalData { get; set; }
}

public class HandledError
{
    public Exception Exception { get; set; } = null!;
    public ErrorSeverity Severity { get; set; }
    public string UserMessage { get; set; } = "";
    public string Component { get; set; } = "";
    public string Operation { get; set; } = "";
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public string CorrelationId { get; set; } = "";
    public bool IsUserNotified { get; set; }
}

public interface IErrorHandler
{
    void HandleError(Exception ex, ErrorSeverity severity, string component, string operation, string? userMessage = null, string? additionalData = null);
    void HandleError(Exception ex, ErrorSeverity severity, string userMessage, params object[] args);
    void NotifyUser(string title, string message);
    IReadOnlyList<HandledError> GetRecentErrors(int count = 100);
    int GetErrorCount(ErrorSeverity minSeverity = ErrorSeverity.Warning);
    void ClearErrors();
}

public class ErrorHandler : IErrorHandler, IDisposable
{
    private readonly ILogger<ErrorHandler> _logger;
    private readonly ConcurrentQueue<HandledError> _errors = new();
    private readonly ConcurrentDictionary<string, int> _errorCounts = new();
    private readonly object _notificationLock = new();
    private readonly Func<string, string, Task>? _notifyUserAsync;
    private int _disposed;

    public ErrorHandler(ILogger<ErrorHandler> logger, Func<string, string, Task>? notifyUserAsync = null)
    {
        _logger = logger;
        _notifyUserAsync = notifyUserAsync;
    }

    public void HandleError(Exception ex, ErrorSeverity severity, string component, string operation, string? userMessage = null, string? additionalData = null)
    {
        var correlationId = CorrelationIdManager.GetCurrentCorrelationId();
        
        var handledError = new HandledError
        {
            Exception = ex,
            Severity = severity,
            UserMessage = userMessage ?? ex.Message,
            Component = component,
            Operation = operation,
            Timestamp = DateTime.UtcNow,
            CorrelationId = correlationId,
            AdditionalData = additionalData
        };

        _errors.Enqueue(handledError);
        
        var errorKey = $"{component}.{operation}";
        _errorCounts.AddOrUpdate(errorKey, _ => 1, (_, count) => count + 1);

        LogError(handledError);

        if (!string.IsNullOrEmpty(userMessage))
        {
            NotifyUser($"Error in {component}", userMessage);
        }
    }

    public void HandleError(Exception ex, ErrorSeverity severity, string userMessage, params object[] args)
    {
        var formattedMessage = string.Format(userMessage, args);
        HandleError(ex, severity, "Unknown", "Unknown", formattedMessage);
    }

    public void NotifyUser(string title, string message)
    {
        if (_notifyUserAsync != null)
        {
            _ = NotifyUserAsync(title, message);
        }
    }

    private async Task NotifyUserAsync(string title, string message)
    {
        try
        {
            await _notifyUserAsync!(title, message);
        }
        catch
        {
        }
    }

    private void LogError(HandledError error)
    {
        var logLevel = error.Severity switch
        {
            ErrorSeverity.Warning => LogLevel.Warning,
            ErrorSeverity.Error => LogLevel.Error,
            ErrorSeverity.Critical => LogLevel.Critical,
            _ => LogLevel.Error
        };

        _logger.Log(logLevel, error.Exception, "[{Component}] {Operation} failed: {Message} (CorrelationId: {CorrelationId})",
            error.Component, error.Operation, error.UserMessage, error.CorrelationId);
    }

    public IReadOnlyList<HandledError> GetRecentErrors(int count = 100)
    {
        var errors = new List<HandledError>();
        var tempQueue = new Queue<HandledError>();

        while (_errors.TryDequeue(out var error))
        {
            errors.Add(error);
            tempQueue.Enqueue(error);
        }

        while (tempQueue.Count > 0)
        {
            _errors.Enqueue(tempQueue.Dequeue());
        }

        return errors.Take(count).ToList();
    }

    public int GetErrorCount(ErrorSeverity minSeverity = ErrorSeverity.Warning)
    {
        var count = 0;
        var tempQueue = new Queue<HandledError>();

        while (_errors.TryDequeue(out var error))
        {
            if (error.Severity >= minSeverity)
                count++;
            tempQueue.Enqueue(error);
        }

        while (tempQueue.Count > 0)
        {
            _errors.Enqueue(tempQueue.Dequeue());
        }

        return count;
    }

    public void ClearErrors()
    {
        while (_errors.TryDequeue(out _)) { }
        _errorCounts.Clear();
    }

    public Dictionary<string, int> GetErrorRatePerComponent()
    {
        var rates = new Dictionary<string, int>();
        var tempQueue = new Queue<HandledError>();

        while (_errors.TryDequeue(out var error))
        {
            rates[error.Component] = rates.GetValueOrDefault(error.Component) + 1;
            tempQueue.Enqueue(error);
        }

        while (tempQueue.Count > 0)
        {
            _errors.Enqueue(tempQueue.Dequeue());
        }

        return rates;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _errors.Clear();
            _errorCounts.Clear();
        }
    }
}
