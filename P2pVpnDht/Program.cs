using System.Windows;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;

namespace P2pVpnDht;

/// <summary>
/// Точка входа приложения.
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Создаём директорию для логов
        var logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
        Directory.CreateDirectory(logDir);

        // Проверяем аргументы командной строки
        if (args.Length > 0 && args[0] == "--cli")
        {
            RunCli(args.Skip(1).ToArray());
            return;
        }

        // Запускаем WPF приложение
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    private static async void RunCli(string[] args)
    {
        using var loggerFactory = LoggerFactory.Create(builder =>
            builder.AddConsole().SetMinimumLevel(LogLevel.Debug));
        var logger = loggerFactory.CreateLogger("P2P-VPN-CLI");

        logger.LogInformation("P2P VPN DHT — CLI mode");

        // Парсим аргументы
        string? networkName = null;
        string? privateKey = null;
        var bootstrapPeers = new List<string>();
        int port = 9876;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--network" when i + 1 < args.Length:
                    networkName = args[++i];
                    break;
                case "--key" when i + 1 < args.Length:
                    privateKey = args[++i];
                    break;
                case "--bootstrap" when i + 1 < args.Length:
                    bootstrapPeers.Add(args[++i]);
                    break;
                case "--port" when i + 1 < args.Length:
                    int.TryParse(args[++i], out port);
                    break;
            }
        }

        if (string.IsNullOrEmpty(networkName))
        {
            logger.LogError("Требуется --network <name>");
            return;
        }

        var config = new Config
        {
            NetworkName = networkName,
            PrivateKeyHex = privateKey,
            UdpPort = port,
            BootstrapPeers = bootstrapPeers,
            DebugLogging = true
        };

        using var node = new Node(config, loggerFactory.CreateLogger<Node>());
        await node.StartAsync();

        logger.LogInformation("Node running. Press Ctrl+C to stop.");

        // Ждём Ctrl+C
        var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (s, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        await Task.Delay(Timeout.Infinite, cts.Token);
        await node.StopAsync();
    }
}
