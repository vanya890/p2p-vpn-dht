using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Bridge;
using P2pVpnDht.Core;
using P2pVpnDht.Logging;

namespace P2pVpnDht;

class Program
{
    private static Node? _node;
    private static UiBridge? _bridge;
    private static FileLoggerProvider? _fileLogger;
    private static CancellationTokenSource _cts = new();

    [STAThread]
    static void Main(string[] args)
    {
        _fileLogger = new FileLoggerProvider();

        var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.AddProvider(_fileLogger);
            builder.SetMinimumLevel(LogLevel.Information);
        });
        var logger = loggerFactory.CreateLogger<Node>();

        var config = ParseArgs(args);
        _node = new Node(config, logger);

        try
        {
            _node.StartAsync(_cts.Token).GetAwaiter().GetResult();
        }
        catch (SocketException sex) when (sex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            MessageBox.Show($"Port {config.UdpPort} is already in use.\n\nTry a different port: --port <number>",
                $"{Constants.AppName} — Port Conflict", MessageBoxButton.OK, MessageBoxImage.Warning);
            _fileLogger?.Dispose();
            return;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Node start failed");
            MessageBox.Show($"Failed to start network node:\n{ex.Message}\n\nCheck logs for details.",
                $"{Constants.AppName} — Startup Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        var bridgePort = Constants.DefaultUiBridgePort;

        try
        {
            _bridge = new UiBridge(_node!, bridgePort, loggerFactory.CreateLogger<UiBridge>());
            _bridge.StartAsync(_cts.Token).GetAwaiter().GetResult();
            _node!.BroadcastEvent = (eventType, data) => _bridge.BroadcastEventAsync(eventType, data);
        }
        catch (SocketException sex) when (sex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            logger.LogWarning("UI Bridge port {Port} busy, trying next port", bridgePort);
            bridgePort++;
            try
            {
                _bridge = new UiBridge(_node!, bridgePort, loggerFactory.CreateLogger<UiBridge>());
                _bridge.StartAsync(_cts.Token).GetAwaiter().GetResult();
            }
            catch (Exception ex2)
            {
                logger.LogError(ex2, "UI Bridge failed on all ports");
                MessageBox.Show($"Cannot start web interface.\n{ex2.Message}",
                    $"{Constants.AppName} — Bridge Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "UI Bridge failed");
        }

        if (string.IsNullOrEmpty(config.PrivateKeyHex))
        {
            config = config with { PrivateKeyHex = _node!.Keys.PrivateKeyHex };
            PersistentConfig.Save(config);
        }
        else
        {
            PersistentConfig.Save(config);
        }

        var app = new Application();
        var window = new MainWindow();
        app.Run(window);

        _cts.Cancel();
        _bridge?.Dispose();
        _node?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5));
        _fileLogger?.Dispose();
    }

    static Config ParseArgs(string[] args)
    {
        string? networkName = null;
        int? port = null;
        var bootstrapPeers = new List<string>();
        string? privateKeyHex = null;
        bool debug = false;
        bool useDefaults = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--network":
                case "-n":
                    if (i + 1 < args.Length) networkName = args[++i];
                    break;
                case "--port":
                case "-p":
                    if (i + 1 < args.Length && int.TryParse(args[++i], out int p)) port = p;
                    break;
                case "--bootstrap":
                case "-b":
                    if (i + 1 < args.Length) bootstrapPeers.Add(args[++i]);
                    break;
                case "--key":
                case "-k":
                    if (i + 1 < args.Length) privateKeyHex = args[++i];
                    break;
                case "--debug":
                    debug = true;
                    break;
                case "--defaults":
                    useDefaults = true;
                    break;
            }
        }

        Config config;
        if (useDefaults)
        {
            config = new Config
            {
                NetworkName = networkName ?? "default",
                UdpPort = port ?? 9876,
                BootstrapPeers = bootstrapPeers,
                PrivateKeyHex = privateKeyHex,
                DebugLogging = debug,
                Mtu = 1400,
                DhtRefreshIntervalSec = 30,
                PexIntervalSec = 15,
                DhtTimeoutMs = 3000
            };
        }
        else
        {
            config = PersistentConfig.Load();
            if (networkName != null) config = config with { NetworkName = networkName };
            if (port != null) config = config with { UdpPort = port.Value };
            if (bootstrapPeers.Count > 0) config = config with { BootstrapPeers = bootstrapPeers };
            if (privateKeyHex != null) config = config with { PrivateKeyHex = privateKeyHex };
            if (debug) config = config with { DebugLogging = true };
        }
        return config;
    }
}
