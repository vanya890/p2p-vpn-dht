using System.Collections.ObjectModel;
using System.Windows;
using Microsoft.Extensions.Logging;
using System.IO;

namespace P2pVpnDht;

public partial class MainWindow : Window
{
    private Node? _node;
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;
        PeersGrid.ItemsSource = _viewModel.Peers;

        // Загрузка сохранённых настроек
        LoadSettings();
    }

    private async void OnCreateNetworkClick(object sender, RoutedEventArgs e)
    {
        var networkName = NetworkNameBox.Text.Trim();
        if (string.IsNullOrEmpty(networkName))
        {
            MessageBox.Show("Введите имя сети", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.AddConsole();
            builder.SetMinimumLevel(LogLevel.Information);
        });

        try
        {
            CreateNetworkBtn.IsEnabled = false;
            JoinNetworkBtn.IsEnabled = false;
            StatusText.Text = "Создание сети...";

            var config = new Config
            {
                NetworkName = networkName,
                UdpPort = 9876,
                BootstrapPeers = string.IsNullOrEmpty(BootstrapBox.Text) 
                    ? Array.Empty<string>() 
                    : new[] { BootstrapBox.Text.Trim() }
            };

            _node = new Node(config, _viewModel.Logger);
            await _node.StartAsync();

            UpdateStatus(true);
            DisconnectBtn.IsEnabled = true;

            // Запуск обновления UI
            StartUiUpdateLoop();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Ошибка создания сети: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            CreateNetworkBtn.IsEnabled = true;
            JoinNetworkBtn.IsEnabled = true;
            StatusText.Text = "Ошибка";
        }
    }

    private async void OnJoinNetworkClick(object sender, RoutedEventArgs e)
    {
        var networkName = NetworkNameBox.Text.Trim();
        var bootstrap = BootstrapBox.Text.Trim();

        if (string.IsNullOrEmpty(networkName))
        {
            MessageBox.Show("Введите имя сети", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrEmpty(bootstrap))
        {
            MessageBox.Show("Для присоединения укажите bootstrap пир (ip:port)", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            CreateNetworkBtn.IsEnabled = false;
            JoinNetworkBtn.IsEnabled = false;
            StatusText.Text = "Присоединение к сети...";

            var config = new Config
            {
                NetworkName = networkName,
                UdpPort = 9876,
                BootstrapPeers = new[] { bootstrap }
            };

            _node = new Node(config, loggerFactory.CreateLogger<Node>());
            await _node.StartAsync();

            UpdateStatus(true);
            DisconnectBtn.IsEnabled = true;
            StartUiUpdateLoop();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Ошибка присоединения: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            CreateNetworkBtn.IsEnabled = true;
            JoinNetworkBtn.IsEnabled = true;
            StatusText.Text = "Ошибка";
        }
    }

    private async void OnDisconnectClick(object sender, RoutedEventArgs e)
    {
        if (_node != null)
        {
            await _node.StopAsync();
            _node = null;
        }

        UpdateStatus(false);
        CreateNetworkBtn.IsEnabled = true;
        JoinNetworkBtn.IsEnabled = true;
        DisconnectBtn.IsEnabled = false;
        _viewModel.Peers.Clear();
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        var settingsWindow = new SettingsWindow();
        settingsWindow.ShowDialog();
    }

    private void OnLogsClick(object sender, RoutedEventArgs e)
    {
        var logsWindow = new LogsWindow();
        logsWindow.ShowDialog();
    }

    private void UpdateStatus(bool connected)
    {
        if (connected)
        {
            StatusIndicator.Fill = System.Windows.Media.Brushes.LimeGreen;
            StatusText.Text = "Подключено";
            MyIpText.Text = $"Мой IP: {_node?.LocalEndpoint.Address}";
            PeerCountText.Text = "Пиров: 0";
        }
        else
        {
            StatusIndicator.Fill = System.Windows.Media.Brushes.Gray;
            StatusText.Text = "Не подключено";
            MyIpText.Text = "";
            PeerCountText.Text = "";
        }
    }

    private void StartUiUpdateLoop()
    {
        Task.Run(async () =>
        {
            while (_node != null)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (_node != null)
                    {
                        var peers = _node.GetKnownPeers();
                        _viewModel.UpdatePeers(peers);
                        PeerCountText.Text = $"Пиров: {peers.Count}";
                    }
                });
                await Task.Delay(1000);
            }
        });
    }

    private void LoadSettings()
    {
        // Загрузка из файла настроек (упрощённо)
        if (File.Exists("settings.json"))
        {
            try
            {
                var json = File.ReadAllText("settings.json");
                var settings = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (settings != null)
                {
                    if (settings.TryGetValue("LastNetwork", out var network))
                        NetworkNameBox.Text = network;
                    if (settings.TryGetValue("LastBootstrap", out var bootstrap))
                        BootstrapBox.Text = bootstrap;
                }
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Failed to load main window settings");
            }
        }
    }

    protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_node != null)
        {
            await _node.StopAsync();
        }
        base.OnClosing(e);
    }
}
