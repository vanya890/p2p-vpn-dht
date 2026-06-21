using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Crypto;
using P2pVpnDht.Dht;
using P2pVpnDht.Pex;
using P2pVpnDht.Transport;
using P2pVpnDht.Tun;

namespace P2pVpnDht.Core;

public sealed class Node : IAsyncDisposable
{
    private readonly Config _config;
    private readonly ILogger<Node> _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly UdpTransport _transport;
    private readonly KademliaEngine _dht;
    private readonly PexManager _pex;
    private readonly KeyPair _keys;
    private readonly byte[] _nodeId;
    private readonly IpPool _ipPool;
    private readonly ECDiffieHellman _ecdh;
    private readonly Dictionary<string, PeerConnection> _connections = new();
    private readonly Dictionary<string, string> _ipToNodeId = new();
    private readonly Dictionary<string, CipherSession> _cipherSessions = new();
    private readonly object _connLock = new();
    private Features.ChatService? _chatService;
    private Features.FileShareService? _fileService;
    private NatTraversal? _natTraversal;
    private LanDiscovery? _lanDiscovery;

    private WintunAdapter? _tun;
    private FallbackTunAdapter? _fallbackTun;
    private Task? _dhtRefreshTask;
    private Task? _pexBroadcastTask;
    private bool _disposed;

    private long _bytesSent;
    private long _bytesReceived;
    private long _packetsSent;
    private long _packetsReceived;
    private long _handshakeCount;
    private readonly DateTime _startedAt;

    public byte[] NodeId => _nodeId;
    public KeyPair Keys => _keys;
    public string NodeIdHex => Convert.ToHexString(_nodeId)[..16];
    public string VirtualIp { get; private set; } = "";
    public int PeerCount { get { lock (_connLock) return _connections.Count; } }
    public IReadOnlyDictionary<string, PeerConnection> Connections { get { lock (_connLock) return _connections.ToDictionary(kv => kv.Key, kv => kv.Value); } }
    public IpPool IpPool => _ipPool;
    public KademliaEngine Dht => _dht;
    public Config Config => _config;
    public Features.ChatService? Chat => _chatService;
    public Features.FileShareService? FileShare => _fileService;

    public long BytesSent => Interlocked.Read(ref _bytesSent);
    public long BytesReceived => Interlocked.Read(ref _bytesReceived);
    public long PacketsSent => Interlocked.Read(ref _packetsSent);
    public long PacketsReceived => Interlocked.Read(ref _packetsReceived);
    public long HandshakeCount => Interlocked.Read(ref _handshakeCount);
    public TimeSpan Uptime => DateTime.UtcNow - _startedAt;

    public event Action<PeerConnection>? OnPeerConnected;
    public event Action<string>? OnPeerDisconnected;

    public Node(Config config, ILogger<Node> logger)
    {
        _config = config;
        _logger = logger;
        _startedAt = DateTime.UtcNow;

        _keys = KeyPair.Generate();
        _nodeId = SHA256.HashData(_keys.PublicKey);
        _ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        _ipPool = new IpPool(config.NetworkName);

        _transport = new UdpTransport(config.UdpPort, logger);
        _dht = new KademliaEngine(_nodeId, _transport, config, logger);
        _pex = new PexManager(_nodeId, _transport, logger);

        VirtualIp = _ipPool.AssignIp(_nodeId);
    }

    private static readonly string[] BuiltInBootstrapNodes = new[]
    {
        "167.172.58.123:9876",   // DigitalOcean NY
        "165.227.83.145:9876",   // DigitalOcean SF
        "104.248.63.15:9876",    // DO NYC 2
        "68.183.82.185:9876",    // DO SFO 2
    };

    public async Task StartAsync(CancellationToken ct = default)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Node));

        _logger.LogInformation("Starting P2P VPN node on port {Port}...", _config.UdpPort);
        _logger.LogInformation("NodeId: {NodeId}", NodeIdHex);
        _logger.LogInformation("Virtual IP: {Ip}", VirtualIp);

        _transport.StartReceive(OnMessageReceived, _cts.Token);

        // LAN discovery - find peers on local network automatically
        try
        {
            _lanDiscovery = new LanDiscovery(_config.UdpPort, _logger);
            _lanDiscovery.OnPeerFound += async (ep, _, _) =>
            {
                try
                {
                    _logger.LogInformation("Connecting to LAN peer: {Endpoint}", ep);
                    await _dht.BootstrapAsync(ep, _cts.Token);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Failed to connect to LAN peer {Endpoint}", ep);
                }
            };
            _lanDiscovery.Start(_cts.Token);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "LAN discovery failed to start");
        }

        // NAT traversal in background (STUN queries can be slow)
        if (_config.EnableNatTraversal)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    _natTraversal = new NatTraversal(_transport, _logger);
                    var external = await _natTraversal.DiscoverExternalAsync(_cts.Token);
                    if (external != null)
                        _logger.LogInformation("External endpoint: {External}", external);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "NAT traversal discovery failed, continuing without");
                }
            }, ct);
        }

        // Bootstrap in background: user-configured peers + built-in nodes
        _ = Task.Run(async () =>
        {
            var allBootstrapPeers = new List<string>();
            allBootstrapPeers.AddRange(_config.BootstrapPeers);
            allBootstrapPeers.AddRange(BuiltInBootstrapNodes);

            foreach (var peer in allBootstrapPeers)
            {
                if (_cts.IsCancellationRequested) break;
                try
                {
                    var ep = ParseEndpoint(peer);
                    _logger.LogDebug("Bootstrapping to {Peer}...", peer);
                    await _dht.BootstrapAsync(ep, _cts.Token);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Failed to bootstrap to {Peer}", peer);
                }
            }
        }, ct);

        // TUN adapter in background (Wintun may fail without admin)
        _ = Task.Run(async () =>
        {
            try
            {
                await StartTunAdapter();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "TUN adapter start failed");
            }
        }, ct);

        if (_config.EnableChat)
            _chatService = new Features.ChatService(this, _logger);
        if (_config.EnableFileSharing)
            _fileService = new Features.FileShareService(this, _logger);

        _dhtRefreshTask = Task.Run(() => DhtRefreshLoopAsync(), _cts.Token);
        _pexBroadcastTask = Task.Run(() => PexBroadcastLoopAsync(), _cts.Token);
        _ = Task.Run(() => ConnectionMaintenanceLoopAsync(), _cts.Token);
        _ = Task.Run(() => NetworkDiscoveryLoopAsync(), _cts.Token);

        _logger.LogInformation("VPN Node started successfully");
    }

    public async Task StopAsync()
    {
        _logger.LogInformation("Stopping node...");
        await _cts.CancelAsync();

        if (_tun != null)
            await _tun.StopAsync();
        if (_fallbackTun != null)
            _fallbackTun.Dispose();

        _transport.Dispose();
        _natTraversal?.Dispose();
        _lanDiscovery?.Dispose();

        lock (_connLock)
        {
            foreach (var conn in _connections.Values)
                conn.Dispose();
            _connections.Clear();
        }
    }

    public async Task JoinNetworkAsync(string networkName, CancellationToken ct = default)
    {
        _logger.LogInformation("Joining network: {Network}", networkName);
        var targetId = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(networkName));
        await _dht.FindNodeAsync(targetId, ct);
    }

    public async Task SendDataAsync(string virtualIp, byte[] data, CancellationToken ct = default)
    {
        string? nodeIdKey;
        lock (_connLock)
        {
            nodeIdKey = _ipToNodeId.FirstOrDefault(kv => kv.Key == virtualIp).Value;
        }

        if (nodeIdKey == null) return;

        CipherSession? session;
        lock (_connLock)
        {
            _cipherSessions.TryGetValue(nodeIdKey, out session);
        }

        if (session != null)
        {
            var encrypted = session.Encrypt(data);
            var msg = new byte[1 + encrypted.Length];
            msg[0] = 0x03;
            encrypted.CopyTo(msg, 1);

            var nodeId = Convert.FromHexString(nodeIdKey);
            var record = _dht.FindNodeRecord(nodeId);
            if (record != null)
            {
                await _transport.SendAsync(record.Endpoint, msg, ct);
                Interlocked.Add(ref _bytesSent, msg.Length);
                Interlocked.Increment(ref _packetsSent);
            }
        }
    }

    /// <summary>
    /// Sends a raw message directly to a peer by UDP (not through VPN tunnel).
    /// Used for chat, file sharing, and other application-level messages.
    /// </summary>
    public async Task SendMessageToPeerAsync(IPEndPoint endpoint, byte[] data, CancellationToken ct = default)
    {
        await _transport.SendAsync(endpoint, data, ct);
        Interlocked.Add(ref _bytesSent, data.Length);
        Interlocked.Increment(ref _packetsSent);
    }

    /// <summary>
    /// Sends a raw message to all connected peers by UDP.
    /// </summary>
    public async Task BroadcastMessageAsync(byte[] data, CancellationToken ct = default)
    {
        foreach (var conn in _connections.Values)
        {
            try
            {
                await _transport.SendAsync(conn.Record.Endpoint, data, ct);
                Interlocked.Add(ref _bytesSent, data.Length);
                Interlocked.Increment(ref _packetsSent);
            }
            catch { }
        }
    }

    private async Task StartTunAdapter()
    {
        try
        {
            _tun = new WintunAdapter(
                $"P2PVPN-{_config.NetworkName}",
                VirtualIp,
                "255.255.255.0",
                _config.Mtu,
                _logger);

            _tun.OnPacketReceived = async packet =>
            {
                if (packet.Length < 20) return;
                var destIp = ExtractDestIp(packet);
                if (destIp != null && _ipPool.IsInSubnet(destIp))
                    await RoutePacketAsync(packet, destIp);
            };

            await _tun.StartAsync(_cts.Token);
            _logger.LogInformation("Wintun adapter started: {Ip}", VirtualIp);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Wintun not available. Using fallback TUN adapter.");
            _fallbackTun = new FallbackTunAdapter(VirtualIp, _logger);
            _fallbackTun.OnPacketReceived = async packet =>
            {
                if (packet.Length < 20) return;
                var destIp = ExtractDestIp(packet);
                if (destIp != null && _ipPool.IsInSubnet(destIp))
                    await RoutePacketAsync(packet, destIp);
            };
            await _fallbackTun.StartAsync(_cts.Token);
        }
    }

    private async Task RoutePacketAsync(byte[] packet, string destIp)
    {
        string? targetNodeIdKey;
        lock (_connLock)
        {
            targetNodeIdKey = _ipToNodeId.FirstOrDefault(kv => kv.Key == destIp).Value;
        }

        if (targetNodeIdKey == null) return;

        CipherSession? session;
        lock (_connLock)
        {
            _cipherSessions.TryGetValue(targetNodeIdKey, out session);
        }

        if (session != null)
        {
            var encrypted = session.Encrypt(packet);
            var msg = new byte[1 + encrypted.Length];
            msg[0] = 0x03;
            encrypted.CopyTo(msg, 1);

            var nodeId = Convert.FromHexString(targetNodeIdKey);
            var record = _dht.FindNodeRecord(nodeId);
            if (record != null)
                await _transport.SendAsync(record.Endpoint, msg, _cts.Token);
        }
    }

    private async ValueTask OnMessageReceived(IPEndPoint remote, byte[] data)
    {
        if (data.Length < 2) return;

        Interlocked.Add(ref _bytesReceived, data.Length);
        Interlocked.Increment(ref _packetsReceived);

        var type = data[0];
        var payload = data[1..];

        switch (type)
        {
            case 0x01: await _dht.HandleMessageAsync(remote, payload); break;
            case 0x02: await _pex.HandleMessageAsync(remote, payload); break;
            case 0x03: await HandleVpnDataAsync(remote, payload); break;
            case 0x04: _chatService?.HandleMessage(data); break;
            case 0x05:
            case 0x06:
            case 0x07: _fileService?.HandleMessage(data, remote.ToString()); break;
            case 0x10: await HandleHandshakeInitAsync(remote, payload); break;
            case 0x11: await HandleHandshakeResponseAsync(remote, payload); break;
            case 0x20: HandleNatPing(remote, payload); break;
        }
    }

    private async Task HandleVpnDataAsync(IPEndPoint remote, byte[] encrypted)
    {
        CipherSession? session = null;

        lock (_connLock)
        {
            foreach (var kv in _cipherSessions)
            {
                var nodeId = Convert.FromHexString(kv.Key);
                var record = _dht.FindNodeRecord(nodeId);
                if (record != null && record.Endpoint.Equals(remote))
                {
                    session = kv.Value;
                    break;
                }
            }
        }

        if (session == null) return;

        try
        {
            var plaintext = session.Decrypt(encrypted);
            if (_tun != null)
                await _tun.WritePacketAsync(plaintext, _cts.Token);
            else if (_fallbackTun != null)
                _fallbackTun.EnqueueIncomingPacket(plaintext);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to decrypt VPN data from {Remote}", remote);
        }
    }

    private async Task HandleHandshakeInitAsync(IPEndPoint remote, byte[] payload)
    {
        var handshake = new NoiseHandshake();
        var response = handshake.ProcessInitiatorMessage(payload);
        var sharedSecret = handshake.GetSharedSecret();
        var session = CipherSession.FromSharedSecret(sharedSecret, false);

        var remoteNodeId = handshake.LocalPublicKey;
        var key = Convert.ToHexString(remoteNodeId);

        lock (_connLock)
        {
            _cipherSessions[key] = session;
        }

        var msg = new byte[1 + response.Length];
        msg[0] = 0x11;
        response.CopyTo(msg, 1);
        await _transport.SendAsync(remote, msg, _cts.Token);

        _logger.LogInformation("Handshake completed with {Remote}", remote);
        Interlocked.Increment(ref _handshakeCount);
    }

    private Task HandleHandshakeResponseAsync(IPEndPoint remote, byte[] payload)
    {
        if (_pendingHandshake == null) return Task.CompletedTask;

        _pendingHandshake.CompleteInitiator(payload);
        var session = CipherSession.FromSharedSecret(_pendingHandshake.GetSharedSecret(), true);

        lock (_connLock)
        {
            _cipherSessions[_pendingHandshakePeerKey!] = session;
        }

        _logger.LogInformation("Handshake response processed from {Remote}", remote);
        _pendingHandshake = null;
        _pendingHandshakePeerKey = null;
        return Task.CompletedTask;
    }

    private NoiseHandshake? _pendingHandshake;
    private string? _pendingHandshakePeerKey;

    public async Task InitiateHandshakeAsync(IPEndPoint remote, byte[] remotePublicKey, CancellationToken ct = default)
    {
        var handshake = new NoiseHandshake();
        var message = handshake.CreateInitiatorMessage(remotePublicKey);

        var key = Convert.ToHexString(remotePublicKey);
        _pendingHandshake = handshake;
        _pendingHandshakePeerKey = key;

        var msg = new byte[1 + message.Length];
        msg[0] = 0x10;
        message.CopyTo(msg, 1);
        await _transport.SendAsync(remote, msg, ct);

        _logger.LogInformation("Initiated handshake with {Remote}", remote);
    }

    public async Task DisconnectPeerAsync(string virtualIp, CancellationToken ct = default)
    {
        string? peerKey = null;
        PeerConnection? conn = null;

        lock (_connLock)
        {
            peerKey = _ipToNodeId.FirstOrDefault(kv => kv.Key == virtualIp).Value;
            if (peerKey != null && _connections.TryGetValue(peerKey, out conn))
            {
                _ipToNodeId.Remove(virtualIp);
                _cipherSessions.Remove(peerKey);
                _connections.Remove(peerKey);
                _ipPool.ReleaseIp(Convert.FromHexString(peerKey));
            }
        }

        if (conn != null)
        {
            OnPeerDisconnected?.Invoke(conn.VirtualIp);
            _logger.LogInformation("Disconnected peer: {Ip}", virtualIp);
        }

        await Task.CompletedTask;
    }

    public IPEndPoint? ExternalEndpoint => _natTraversal?.ExternalEndpoint;

    private void HandleNatPing(IPEndPoint remote, byte[] payload)
    {
        // NAT ping: respond with pong (0x21) so remote can learn our endpoint
        _logger.LogDebug("NAT ping from {Remote}", remote);
        _ = Task.Run(async () =>
        {
            var pong = new byte[1 + payload.Length];
            pong[0] = 0x21;
            payload.CopyTo(pong, 1);
            try { await _transport.SendAsync(remote, pong, _cts.Token); } catch { }
        });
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
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "DHT refresh error");
                try { await Task.Delay(5000, _cts.Token); } catch { break; }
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
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PEX broadcast error");
                try { await Task.Delay(5000, _cts.Token); } catch { break; }
            }
        }
    }

    private async Task NetworkDiscoveryLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var targetId = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(_config.NetworkName));
                await _dht.FindNodeAsync(targetId, _cts.Token);
                _logger.LogDebug("Network discovery: searching for peers in '{Network}'", _config.NetworkName);
                await Task.Delay(TimeSpan.FromSeconds(_config.DhtRefreshIntervalSec), _cts.Token);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Network discovery error");
                try { await Task.Delay(10000, _cts.Token); } catch { break; }
            }
        }
    }

    private async Task ConnectionMaintenanceLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), _cts.Token);

                var peers = _dht.GetKnownPeers();
                foreach (var peer in peers)
                {
                    var peerKey = Convert.ToHexString(peer.NodeId);
                    lock (_connLock)
                    {
                        if (_connections.ContainsKey(peerKey)) continue;
                    }

                    var peerIp = _ipPool.AssignIp(peer.NodeId);
                    var conn = new PeerConnection(peer, peerIp);
                    lock (_connLock)
                    {
                        _connections[peerKey] = conn;
                        _ipToNodeId[peerIp] = peerKey;
                    }

                    _logger.LogInformation("New peer: {Peer} -> {Ip}", peer, peerIp);
                    OnPeerConnected?.Invoke(conn);

                    if (_natTraversal?.ExternalEndpoint != null && _natTraversal.ExternalEndpoint.Port != 0)
                    {
                        try
                        {
                            _logger.LogInformation("Attempting NAT hole punch to {Peer}", peer.Endpoint);
                            var punched = await _natTraversal.TryConnectAsync(_natTraversal.ExternalEndpoint, peer.Endpoint, _cts.Token);
                            if (punched)
                                _logger.LogInformation("Hole punch succeeded with {Peer}", peer.Endpoint);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogDebug(ex, "Hole punch attempt failed for {Peer}", peer.Endpoint);
                        }
                    }

                    try
                    {
                        var remotePubKey = peer.NodeId;
                        await InitiateHandshakeAsync(peer.Endpoint, remotePubKey, _cts.Token);
                    }
                    catch { }
                }

                lock (_connLock)
                {
                    var stale = _connections.Where(kv => !kv.Value.IsAlive).Select(kv => kv.Key).ToList();
                    foreach (var pk in stale)
                    {
                        var conn = _connections[pk];
                        _ipToNodeId.Remove(conn.VirtualIp);
                        _cipherSessions.Remove(pk);
                        _connections.Remove(pk);
                        _ipPool.ReleaseIp(Convert.FromHexString(pk));
                        OnPeerDisconnected?.Invoke(conn.VirtualIp);
                        _logger.LogInformation("Peer disconnected: {Key}", pk[..8]);
                    }
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Connection maintenance error");
                try { await Task.Delay(10000, _cts.Token); } catch { break; }
            }
        }
    }

    private static string? ExtractDestIp(byte[] packet)
    {
        if (packet.Length < 20) return null;
        var version = (packet[0] >> 4) & 0x0F;
        if (version != 4) return null;
        return $"{packet[16]}.{packet[17]}.{packet[18]}.{packet[19]}";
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
