using System.Windows;
using System.IO;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Logging;

namespace P2pVpnDht;

public partial class LogsWindow : Window
{
    private readonly List<string> _logEntries = new();
    private readonly ILogger _logger;

    public LogsWindow()
    {
        var loggerFactory = LoggerFactory.Create(builder => builder.AddConsole());
        _logger = loggerFactory.CreateLogger<LogsWindow>();
        InitializeComponent();
        LoadLogFile();
    }

    private void LoadLogFile()
    {
        var logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "p2pvpn.log");
        if (File.Exists(logPath))
        {
            try
            {
                var lines = File.ReadAllLines(logPath);
                _logEntries.AddRange(lines);
                UpdateDisplay();
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Failed to load log file: {Path}", logPath);
            }
        }
        else
        {
            LogsTextBox.Text = "Лог-файл не найден.\nЛоги сохраняются в: " + logPath;
        }
    }

    private void UpdateDisplay()
    {
        LogsTextBox.Text = string.Join("\n", _logEntries);
        LogCountText.Text = $"{_logEntries.Count} записей";

        if (AutoScrollBox.IsChecked == true)
            LogsTextBox.ScrollToEnd();
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        _logEntries.Clear();
        LogsTextBox.Text = "";
        LogCountText.Text = "0 записей";

        var logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "p2pvpn.log");
        if (File.Exists(logPath))
        {
            try { File.Delete(logPath); } catch (Exception ex) { _logger?.LogWarning(ex, "Failed to delete log file: {Path}", logPath); }
        }
    }

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
            FileName = "p2pvpn-logs.txt"
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                File.WriteAllLines(dialog.FileName, _logEntries);
                MessageBox.Show("Логи экспортированы", "P2P VPN DHT", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка экспорта: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
