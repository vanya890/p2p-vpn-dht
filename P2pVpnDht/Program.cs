using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Bridge;
using P2pVpnDht.Core;
using P2pVpnDht.Logging;
using P2pVpnDht.SystemTray;

namespace P2pVpnDht;

class Program
{
    private static Node? _node;
    private static UiBridge? _bridge;
    private static FileLoggerProvider? _fileLogger;
    private static TrayIcon? _tray;
    private static CancellationTokenSource _cts = new();

    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        _fileLogger = new FileLoggerProvider();

        var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.AddProvider(_fileLogger);
            builder.SetMinimumLevel(LogLevel.Information);
        });
        var logger = loggerFactory.CreateLogger<Node>();

        var config = ParseArgs(args);
        _node = new Node(config, logger);

        Application.ThreadException += (_, e) =>
        {
            logger.LogError(e.Exception, "GUI thread exception");
        };
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                logger.LogCritical(ex, "Unhandled domain exception");
        };

        // Start backend synchronously BEFORE showing the GUI window
        // This ensures the HTTP/WebSocket listener is ready when WebView2 navigates
        try
        {
            _node.StartAsync(_cts.Token).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Node start failed");
        }

        var bridgePort = Constants.DefaultUiBridgePort;

        try
        {
            _bridge = new UiBridge(_node!, bridgePort, loggerFactory.CreateLogger<UiBridge>());
            _bridge.StartAsync(_cts.Token).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "UI Bridge failed");
        }

        PersistentConfig.Save(config);

        // Launch main GUI window (WebView2 hosting React UI)
        var guiForm = new Gui.MainForm($"http://127.0.0.1:{bridgePort}");
        guiForm.FormClosed += (_, _) => _cts.Cancel();

        _tray = new TrayIcon(_node!, loggerFactory.CreateLogger<TrayIcon>());
        _tray.OnExit += () => { guiForm.Close(); _cts.Cancel(); };

        // Background status loop
        _ = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                try { await Task.Delay(5000, _cts.Token); _tray?.UpdateStatus(); }
                catch (OperationCanceledException) { break; }
                catch { }
            }
        });

        Application.Run(guiForm);

        _cts.Cancel();
        _tray?.Dispose();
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
