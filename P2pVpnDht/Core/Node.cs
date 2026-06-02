using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Crypto;
using P2pVpnDht.Dht;
using P2pVpnDht.Pex;
using P2pVpnDht.Transport;
using P2pVpnDht.Tun;

namespace P2pVpnDht.Core;

/// <summary>
/// Главный класс узла P2P VPN.
/// Управляет DHT, PEX, криптографией и TUN-адаптером.
/// </summary>
public sealed class Node : IAsyncDisposable
{
    private readonly Config _config;
    private readonly ILogger<Node> _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly UdpTransport _transport;
    private readonly KademliaEngine _dht;
    private readonly PexManager _pex;
    private readonly CipherSession? _cipher; // null пока нет подключённых пиров
    private WintunAdapter? _tun;
    private Task? _dhtRefreshTask;
    private Task? _pexBroadcastTask;
    private Task? _tunReadTask;
    private bool _disposed;

    public byte[] NodeId { get; }
    public KeyPair Keys { get; }
    public IPEndPoint LocalEndpoint { get; }

    public Node(Config config, ILogger<Node> logger)
    {
        _config = config;
        _logger = logger;

        // Генерируем или загружаем ключи
        Keys = string.IsNullOrEmpty(config.PrivateKeyHex)
            ? KeyPair.Generate()
            : KeyPair.FromPrivateKeyHex(config.PrivateKeyHex);

        // NodeID = SHA256(public key)
        NodeId = Sodium.Generic.HashSHA256(Keys.PublicKey);

        LocalEndpoint = new IPEndPoint(IPAddress.Any, config.UdpPort);

        _transport = new UdpTransport(config.UdpPort, logger);
        _dht = new KademliaEngine(NodeId, _transport, config, logger);
        _pex = new PexManager(NodeId, _transport, logger);

        _logger.LogInformation("Node initialized: NodeID={NodeId}", Convert.ToHexString(NodeId)[..16]);
    }

    /// <summary>
    /// Запускает узел: DHT bootstrap, PEX, TUN adapter.
    /// </summary>
    public async Task StartAsync(CancellationToken ct = default)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Node));

        _logger.LogInformation("Starting P2P VPN node on port {Port}...", _config.UdpPort);

        // Запускаем транспорт
        _transport.StartReceive(OnMessageReceived, _cts.Token);

        // Bootstrap в DHT
        if (_config.BootstrapPeers.Count > 0)
        {
            foreach (var peer in _config.BootstrapPeers)
            {
                var ep = ParseEndpoint(peer);
                _logger.LogInformation("Bootstrapping to {Peer}...", peer);
                await _dht.BootstrapAsync(ep, ct);
            }
        }
        else
        {
            _logger.LogWarning("No bootstrap peers specified. Node will be isolated until peers connect.");
        }

        // Запускаем TUN адаптер
        var subnetPrefix = NetworkName.GetSubnetPrefix(_config.NetworkName);
        var myIp = NetworkName.GetPeerIp(_config.NetworkName, NodeId);
        _tun = new WintunAdapter($"P2PVPN-{_config.NetworkName}", myIp, "255.255.255.0", _config.Mtu, _logger);
        await _tun.StartAsync(_cts.Token);

        _tunReadTask = Task.Run(async () => await TunReadLoopAsync(), _cts.Token);

        // Фоновые задачи
        _dhtRefreshTask = Task.Run(async () => await DhtRefreshLoopAsync(), _cts.Token);
        _pexBroadcastTask = Task.Run(async () => await PexBroadcastLoopAsync(), _cts.Token);

        _logger.LogInformation("Node started. My IP: {Ip}", myIp);
    }

    /// <summary>
    /// Останавливает узел.
    /// </summary>
    public async Task StopAsync()
    {
        _logger.LogInformation("Stopping node...");
        await _cts.CancelAsync();

        if (_tun != null)
            await _tun.StopAsync();

        _transport.Dispose();
    }

    private async ValueTask OnMessageReceived(IPEndPoint remote, byte[] data)
    {
        if (data.Length < 2) return;

        var type = data[0];
        var payload = data.AsMemory(1);

        switch (type)
        {
            case 0x01: // DHT
                await _dht.HandleMessageAsync(remote, payload.ToArray());
                break;
            case 0x02: // PEX
                await _pex.HandleMessageAsync(remote, payload.ToArray());
                break;
            case 0x03: // VPN Data
                await HandleVpnDataAsync(remote, payload);
                break;
        }
    }

    private async Task HandleVpnDataAsync(IPEndPoint remote, ReadOnlyMemory<byte> encrypted)
    {
        // TODO: decrypt and write to TUN
        // Для MVP: просто логируем
        if (_config.DebugLogging)
            _logger.LogDebug("Received VPN data from {Remote} ({Len} bytes)", remote, encrypted.Length);
    }

    private async Task TunReadLoopAsync()
    {
        if (_tun == null) return;

        var buffer = new byte[_config.Mtu];
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var len = await _tun.ReadPacketAsync(buffer, _cts.Token);
                if (len == 0) continue;

                // TODO: encrypt and send via UDP
                // Для MVP: логируем
                if (_config.DebugLogging)
                    _logger.LogDebug("TUN packet: {Len} bytes", len);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading from TUN");
                await Task.Delay(100, _cts.Token);
            }
        }
    }

    private async Task DhtRefreshLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await _dht.RefreshAsync(_cts.Token);
                await Task.Delay(TimeSpan.FromSeconds(_config.DhtRefreshIntervalSec), _cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "DHT refresh error");
                await Task.Delay(5000, _cts.Token);
            }
        }
    }

    private async Task PexBroadcastLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var knownPeers = _dht.GetKnownPeers();
                await _pex.BroadcastAsync(knownPeers, _cts.Token);
                await Task.Delay(TimeSpan.FromSeconds(_config.PexIntervalSec), _cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PEX broadcast error");
                await Task.Delay(5000, _cts.Token);
            }
        }
    }

    private static IPEndPoint ParseEndpoint(string s)
    {
        var parts = s.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], out var port))
            throw new ArgumentException($"Invalid endpoint: {s}. Expected ip:port");
        return new IPEndPoint(IPAddress.Parse(parts[0]), port);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await StopAsync();
        _cts.Dispose();
    }
}
