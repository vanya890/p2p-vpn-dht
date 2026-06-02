using System;

namespace P2PVPN.Core.Interfaces
{
    /// <summary>
    /// Interface for logging
    /// </summary>
    public interface ILogger
    {
        void Debug(string message);
        void Info(string message);
        void Warning(string message);
        void Error(string message, Exception? ex = null);
    }

    /// <summary>
    /// Default logger implementation
    /// </summary>
    public class ConsoleLogger : ILogger
    {
        private readonly string _prefix;

        public ConsoleLogger(string prefix = "P2PVPN")
        {
            _prefix = prefix;
        }

        public void Debug(string message) => Log("DEBUG", message);
        public void Info(string message) => Log("INFO", message);
        public void Warning(string message) => Log("WARN", message);
        public void Error(string message, Exception? ex = null)
        {
            Log("ERROR", message);
            if (ex != null)
                Console.WriteLine($"  Exception: {ex}");
        }

        private void Log(string level, string message)
        {
            Console.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{_prefix}] {level}: {message}");
        }
    }
}
