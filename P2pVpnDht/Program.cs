using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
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
    private static bool _trayMode;

    static async Task Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        _fileLogger = new FileLoggerProvider();

        var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.AddConsole(options => options.FormatterName = ConsoleFormatterNames.Simple);
            builder.AddProvider(_fileLogger);
            builder.SetMinimumLevel(LogLevel.Debug);
        });
        var logger = loggerFactory.CreateLogger<Node>();

        var logDir = _fileLogger.LogDirectory;
        PrintBanner();
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.WriteLine($"  Logs: {logDir}");
        Console.ResetColor();
        Console.WriteLine();

        var config = ParseArgs(args);

        _node = new Node(config, logger);
        _node.OnPeerConnected += conn =>
        {
            PrintConnected(conn);
        };
        _node.OnPeerDisconnected += ip =>
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"  [-] Peer disconnected: {ip}");
            Console.ResetColor();
        };

        await _node.StartAsync(_cts.Token);

        // Start WebSocket bridge for UI
        try
        {
            _bridge = new UiBridge(_node, 8765, loggerFactory.CreateLogger<UiBridge>());
            await _bridge.StartAsync(_cts.Token);
            Console.ForegroundColor = ConsoleColor.DarkCyan;
            Console.WriteLine($"  UI Bridge: ws://127.0.0.1:8765");
            Console.ResetColor();
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"  UI Bridge failed: {ex.Message}");
            Console.ResetColor();
        }

        // Save config for next time
        PersistentConfig.Save(config);

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"  NodeId:      {_node.NodeIdHex}...");
        Console.WriteLine($"  Virtual IP:  {_node.VirtualIp}");
        Console.WriteLine($"  Network:     {config.NetworkName}");
        Console.WriteLine($"  UDP Port:    {config.UdpPort}");
        Console.WriteLine($"  Bootstrap:   {(config.BootstrapPeers.Count > 0 ? string.Join(", ", config.BootstrapPeers) : "none")}");
        Console.ResetColor();
        Console.WriteLine();

        if (config.BootstrapPeers.Count == 0)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("  TIP: To connect to another node, run with --bootstrap <ip:port>");
            Console.WriteLine("       or type 'connect <ip:port>' in the console.");
            Console.ResetColor();
            Console.WriteLine();
        }

        // Start system tray icon if --tray or --minimize
        if (_trayMode)
        {
            _tray = new TrayIcon(_node!, loggerFactory.CreateLogger<TrayIcon>());
            _tray.OnShowConsole += () => { };
            _tray.OnExit += () => _cts.Cancel();
            _tray.UpdateStatus();
            Console.ForegroundColor = ConsoleColor.DarkCyan;
            Console.WriteLine($"  System tray active. Double-click tray icon to open console.");
            Console.ResetColor();
        }

        _ = StatusLoopAsync(_cts.Token);

        if (_trayMode)
        {
            // In tray mode, run a WinForms message loop for the tray icon
            _ = Task.Run(() =>
            {
                var cts = _cts;
                while (!cts.IsCancellationRequested)
                {
                    System.Windows.Forms.Application.DoEvents();
                    System.Threading.Thread.Sleep(50);
                }
            });
        }

        await RunCliAsync(_cts.Token);
    }

    static void PrintBanner()
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("  ╔══════════════════════════════════════════════════════╗");
        Console.WriteLine("  ║       P2P VPN — DHT Peer-to-Peer Network            ║");
        Console.WriteLine("  ║   Decentralized VPN without central relay servers   ║");
        Console.WriteLine("  ╚══════════════════════════════════════════════════════╝");
        Console.ResetColor();
        Console.WriteLine();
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
                case "--tray":
                    _trayMode = true;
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

    static async Task RunCliAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var line = await Task.Run(() => Console.ReadLine(), ct);
                if (line == null) break;

                line = line.Trim();
                if (string.IsNullOrEmpty(line)) continue;

                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var cmd = parts[0].ToLower();

                switch (cmd)
                {
                    case "help":
                    case "?":
                        PrintHelp();
                        break;
                    case "status":
                        PrintStatus();
                        break;
                    case "peers":
                    case "list":
                        PrintPeers();
                        break;
                    case "connect":
                    case "join":
                        if (parts.Length > 1)
                            await ConnectToPeerAsync(parts[1], ct);
                        else
                            Console.WriteLine("  Usage: connect <ip:port>");
                        break;
                    case "ping":
                        if (parts.Length > 1)
                            await PingPeerAsync(parts[1], ct);
                        else
                            Console.WriteLine("  Usage: ping <virtual_ip>");
                        break;
                    case "network":
                    case "net":
                        if (parts.Length > 1)
                            await _node!.JoinNetworkAsync(parts[1], ct);
                        else
                            Console.WriteLine($"  Current network: {_node!.Config.NetworkName}");
                        break;
                    case "stats":
                        PrintStats();
                        break;
                    case "key":
                        Console.WriteLine($"  Public:  {_node!.Keys.PublicKeyHex}");
                        Console.WriteLine($"  Private: {_node!.Keys.PrivateKeyHex}");
                        break;
                    case "clear":
                        Console.Clear();
                        break;
                    case "save":
                        PersistentConfig.Save(_node!.Config);
                        Console.WriteLine("  Config saved.");
                        break;
                    case "chat":
                        if (parts.Length > 1 && _node?.Chat != null)
                        {
                            var text = string.Join(' ', parts[1..]);
                            await _node.Chat.SendAsync(text, ct);
                        }
                        else
                            Console.WriteLine("  Usage: chat <message>");
                        break;
                    case "share":
                        if (parts.Length > 1 && _node?.FileShare != null)
                        {
                            await _node.FileShare.ShareFileAsync(parts[1], ct);
                        }
                        else
                            Console.WriteLine("  Usage: share <filepath>");
                        break;
                    case "send":
                        if (parts.Length >= 3 && _node?.FileShare != null)
                        {
                            await _node.FileShare.SendFileAsync(parts[1], parts[2], ct);
                        }
                        else
                            Console.WriteLine("  Usage: send <virtual_ip> <filepath>");
                        break;
                    case "history":
                        if (_node?.Chat != null)
                        {
                            foreach (var msg in _node.Chat.History.TakeLast(20))
                                Console.WriteLine($"  [{msg.Timestamp:HH:mm:ss}] {msg.SenderIp}: {msg.Text}");
                        }
                        break;
                    case "logs":
                        var logDir = _fileLogger?.LogDirectory ?? "N/A";
                        Console.WriteLine($"  Log directory: {logDir}");
                        if (Directory.Exists(logDir))
                        {
                            foreach (var f in Directory.GetFiles(logDir, "*.log").OrderByDescending(f => f).Take(10))
                            {
                                var fi = new FileInfo(f);
                                Console.WriteLine($"    {fi.Name} ({fi.Length} bytes)");
                            }
                        }
                        break;
                    case "quit":
                    case "exit":
                        _cts.Cancel();
                        break;
                    default:
                        Console.WriteLine($"  Unknown command: {cmd}. Type 'help' for commands.");
                        break;
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"  Error: {ex.Message}");
                Console.ResetColor();
            }
        }

        if (_bridge != null)
            _bridge.Dispose();
        if (_tray != null)
            _tray.Dispose();
        if (_node != null)
            await _node.StopAsync();
        _fileLogger?.Dispose();
    }

    static void PrintHelp()
    {
        Console.ForegroundColor = ConsoleColor.White;
        Console.WriteLine("  Commands:");
        Console.WriteLine("  ─────────────────────────────────────────────────────");
        Console.WriteLine("  status              Show node status");
        Console.WriteLine("  peers               List connected peers");
        Console.WriteLine("  connect <ip:port>   Connect to a peer");
        Console.WriteLine("  ping <virtual_ip>   Ping a peer over VPN");
        Console.WriteLine("  network [name]      Show/change network");
        Console.WriteLine("  chat <message>      Send chat message to all peers");
        Console.WriteLine("  share <filepath>    Share a file with all peers");
        Console.WriteLine("  send <ip> <file>    Send file to specific peer");
        Console.WriteLine("  history             Show chat history");
        Console.WriteLine("  stats               Show network statistics");
        Console.WriteLine("  key                 Show cryptographic keys");
        Console.WriteLine("  logs                Show log files");
        Console.WriteLine("  save                Save current config");
        Console.WriteLine("  clear               Clear screen");
        Console.WriteLine("  quit                Exit");
        Console.WriteLine("  ─────────────────────────────────────────────────────");
        Console.WriteLine("  Options: --network <name> --port <port>");
        Console.WriteLine("           --bootstrap <ip:port> --debug");
        Console.ResetColor();
    }

    static void PrintStatus()
    {
        if (_node == null) return;
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine($"  Node:     {_node.NodeIdHex}...");
        Console.WriteLine($"  IP:       {_node.VirtualIp}");
        Console.WriteLine($"  Network:  {_node.Config.NetworkName}");
        Console.WriteLine($"  DHT:      {_node.Dht.PeerCount} peers known");
        Console.WriteLine($"  Active:   {_node.PeerCount} connections");
        Console.ResetColor();
    }

    static void PrintPeers()
    {
        if (_node == null) return;
        var conns = _node.Connections;
        if (conns.Count == 0)
        {
            Console.WriteLine("  No connected peers.");
            return;
        }

        Console.ForegroundColor = ConsoleColor.White;
        Console.WriteLine("  ┌──────────────────┬───────────────────┬────────────────┬──────────┐");
        Console.WriteLine("  │ NodeId           │ Virtual IP        │ Endpoint       │ Status   │");
        Console.WriteLine("  ├──────────────────┼───────────────────┼────────────────┼──────────┤");

        foreach (var kv in conns)
        {
            var id = kv.Key[..16];
            var ip = kv.Value.VirtualIp;
            var ep = kv.Value.Record.Endpoint.ToString();
            var status = kv.Value.IsAlive ? "ONLINE" : "STALE";
            var color = kv.Value.IsAlive ? ConsoleColor.Green : ConsoleColor.DarkGray;

            Console.ForegroundColor = color;
            Console.WriteLine($"  │ {id,-16} │ {ip,-17} │ {ep,-14} │ {status,-8} │");
        }

        Console.WriteLine("  └──────────────────┴───────────────────┴────────────────┴──────────┘");
        Console.ResetColor();
    }

    static async Task ConnectToPeerAsync(string address, CancellationToken ct)
    {
        if (_node == null) return;
        try
        {
            var parts = address.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[1], out int port))
            {
                Console.WriteLine("  Invalid address. Use: ip:port");
                return;
            }

            var endpoint = new IPEndPoint(IPAddress.Parse(parts[0]), port);
            await _node.Dht.BootstrapAsync(endpoint, ct);
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"  Connecting to {address}...");
            Console.ResetColor();
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"  Failed: {ex.Message}");
            Console.ResetColor();
        }
    }

    static async Task PingPeerAsync(string virtualIp, CancellationToken ct)
    {
        if (_node == null) return;
        try
        {
            var icmpPacket = BuildIcmpEchoRequest();
            await _node.SendDataAsync(virtualIp, icmpPacket, ct);
            Console.WriteLine($"  Pinging {virtualIp}...");
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"  Ping failed: {ex.Message}");
            Console.ResetColor();
        }
    }

    static void PrintStats()
    {
        if (_node == null) return;
        var dhtPeers = _node.Dht.GetKnownPeers();
        var conns = _node.Connections;
        var aliveCount = conns.Values.Count(c => c.IsAlive);

        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("  ── Statistics ─────────────────────────");
        Console.WriteLine($"  DHT peers known:    {dhtPeers.Count}");
        Console.WriteLine($"  Active connections: {aliveCount}");
        Console.WriteLine($"  Total connections:  {conns.Count}");
        Console.WriteLine($"  Virtual IPs:        {_node.IpPool.GetAllAssigned().Count}");
        Console.WriteLine("  ────────────────────────────────────────");
        Console.ResetColor();
    }

    static void PrintConnected(PeerConnection conn)
    {
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"  [+] Peer connected: {conn.VirtualIp} ({Convert.ToHexString(conn.Record.NodeId)[..8]}...)");
        Console.ResetColor();
    }

    static byte[] BuildIcmpEchoRequest()
    {
        var packet = new byte[28];
        packet[0] = 0x45;
        packet[2] = 0x00;
        packet[3] = 0x1c;
        packet[8] = 64;
        packet[9] = 0x01;

        if (_node != null)
        {
            var myIpBytes = IPAddress.Parse(_node.VirtualIp).GetAddressBytes();
            Array.Copy(myIpBytes, 0, packet, 12, 4);
        }

        packet[20] = 0x08;
        packet[21] = 0x00;

        ushort checksum = 0;
        for (int i = 0; i < packet.Length; i += 2)
            checksum += (ushort)((packet[i] << 8) | packet[i + 1]);
        checksum = (ushort)~((checksum >> 16) + (checksum & 0xFFFF));
        packet[22] = (byte)(checksum >> 8);
        packet[23] = (byte)(checksum & 0xFF);

        return packet;
    }

    static async Task StatusLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(30000, ct);
                _tray?.UpdateStatus();
                if (_node != null && _node.PeerCount > 0)
                {
                    var conns = _node.Connections;
                    var alive = conns.Values.Count(c => c.IsAlive);
                    Console.WriteLine($"  [{DateTime.Now:HH:mm:ss}] Peers: {alive} active, DHT: {_node.Dht.PeerCount} known");
                }
            }
            catch (OperationCanceledException) { break; }
        }
    }
}
