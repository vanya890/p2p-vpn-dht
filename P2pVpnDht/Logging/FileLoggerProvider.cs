using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;
using System.IO;

namespace P2pVpnDht.Logging;

/// <summary>
/// File logger that writes rotating log files to a logs directory.
/// Creates a new log file each day and auto-cleans files older than 30 days.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _logDir;
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new();
    private readonly ILogger<FileLoggerProvider>? _logger;

    public FileLoggerProvider(string? logDir = null)
    {
        _logDir = logDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Constants.AppDataFolder, "logs");

        Directory.CreateDirectory(_logDir);
        _logger = null;
        CleanupOldLogs();
    }

    public string LogDirectory => _logDir;

    public ILogger CreateLogger(string categoryName)
    {
        return _loggers.GetOrAdd(categoryName, name => new FileLogger(_logDir, name));
    }

    public void Dispose()
    {
        foreach (var logger in _loggers.Values)
            logger.Dispose();
        _loggers.Clear();
    }

    private void CleanupOldLogs()
    {
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-Constants.LogRetentionDays);
            foreach (var file in Directory.GetFiles(_logDir, "*.log"))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                    File.Delete(file);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to cleanup old log files");
        }
    }
}

internal sealed class FileLogger : ILogger, IDisposable
{
    private readonly string _filePath;
    private readonly string _categoryName;
    private readonly object _lock = new();
    private bool _disposed;

    public FileLogger(string logDir, string categoryName)
    {
        _categoryName = categoryName;
        var date = DateTime.Now.ToString("yyyy-MM-dd");
        var safeName = categoryName.Replace('.', '_');
        _filePath = Path.Combine(logDir, $"{date}_{safeName}.log");
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (_disposed) return;

        var timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
        var level = logLevel.ToString().PadRight(8);
        var message = formatter(state, exception);
        var threadId = Environment.CurrentManagedThreadId;

        var line = $"[{timestamp}] [{level}] [{_categoryName}] [T{threadId}] {message}";
        if (exception != null)
            line += $"\n  Exception: {exception}";

        lock (_lock)
        {
            try
            {
                File.AppendAllText(_filePath, line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Never crash on logging failure
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
    }
}
