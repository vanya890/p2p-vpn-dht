using System.Buffers;
using System.Collections.Concurrent;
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
using P2pVpnDht.Logging;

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
    private readonly Dictionary<string, CipherSession> _endpointToSession = new();
    private readonly object _connLock = new();
    private readonly NetworkStore _networkStore = new();
    private readonly ChannelStore _channelStore = new();
    private readonly ContactStore _contactStore = new();
    private readonly RoleStore _roleStore = new();
    private readonly ConcurrentDictionary<string, (int Count, long WindowStartMs)> _rateLimiter = new();
    private const int MaxMessagesPerIpPerSecond = 100;
    private Features.ChatService? _chatService;
    private Features.FileShareService? _fileService;
    private NatTraversal? _natTraversal;
    private LanDiscovery? _lanDiscovery;

    private WintunAdapter? _tun;
    private Task? _tunStartTask;
    private readonly bool _enableTunAdapter;
    private int _stopStarted;
    private Task? _dhtRefreshTask;
    private Task? _pexBroadcastTask;
    private Task? _connectionMaintenanceTask;
    private Task? _networkDiscoveryTask;
    private Task? _qosMonitorTask;
    private readonly object _pendingHandshakeLock = new();
    private bool _disposed;

    private long _bytesSent;
    private long _bytesReceived;
    private long _packetsSent;
    private long _packetsReceived;
    private long _handshakeCount;
    private readonly DateTime _startedAt;

    public byte[] NodeId => _nodeId;
    public KeyPair Keys => _keys;
    public string NodeIdHex => Convert.ToHexString(_nodeId)[..Constants.NodeIdDisplayLength];
    public string VirtualIp { get; private set; } = "";
    public int PeerCount { get { lock (_connLock) return _connections.Count; } }
    public IReadOnlyDictionary<string, PeerConnection> Connections => _connections;
    public IpPool IpPool => _ipPool;
    public KademliaEngine Dht => _dht;
    public Config Config => _config;
    public Features.ChatService? Chat => _chatService;
    public Features.FileShareService? FileShare => _fileService;
    public NetworkStore NetworkStore => _networkStore;
    public ChannelStore ChannelStore => _channelStore;
    public ContactStore ContactStore => _contactStore;
    public RoleStore RoleStore => _roleStore;

    public long BytesSent => Interlocked.Read(ref _bytesSent);
    public long BytesReceived => Interlocked.Read(ref _bytesReceived);
    public long PacketsSent => Interlocked.Read(ref _packetsSent);
    public long PacketsReceived => Interlocked.Read(ref _packetsReceived);
    public long HandshakeCount => Interlocked.Read(ref _handshakeCount);
    public TimeSpan Uptime => DateTime.UtcNow - _startedAt;

    public event Action<PeerConnection>? OnPeerConnected;
    public event Action<string>? OnPeerDisconnected;

    /// <summary>
    /// Optional hook used by the UI bridge to push server-side events (e.g. channel_message)
    /// to connected WebSocket clients. Set by UiBridge after construction.
    /// </summary>
    public Func<string, object, ValueTask>? BroadcastEvent { get; set; }

    public Node(Config config, ILogger<Node> logger, bool enableTunAdapter = true)
    {
        _config = config;
        _enableTunAdapter = enableTunAdapter;
        _logger = logger;
        _startedAt = DateTime.UtcNow;

        _keys = !string.IsNullOrEmpty(config.PrivateKeyHex)
            ? KeyPair.FromPrivateKeyHex(config.PrivateKeyHex)
            : KeyPair.Generate();
        _nodeId = SHA256.HashData(_keys.PublicKey);
        _ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        _ipPool = new IpPool(config.NetworkName);

        _transport = new UdpTransport(config.UdpPort, logger);
        _dht = new KademliaEngine(_nodeId, _transport, config, logger);
        _pex = new PexManager(_nodeId, _transport, logger);
        _pex.OnPeerDiscovered += record =>
        {
            if (record.NodeId.Any(b => b != 0))
                _dht.AddOrUpdatePeer(record);
        };

        VirtualIp = _ipPool.AssignIp(_nodeId);
        _contactStore.SetMyProfile(NodeIdHex, "User");
    }

    public Task StartAsync(CancellationToken ct = default)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Node));

        _logger.LogInformation("Starting P2P VPN node on port {Port}...", _config.UdpPort);
        _logger.LogInformation("NodeId: {NodeId}", NodeIdHex);
        _logger.LogInformation("Virtual IP: {Ip}", VirtualIp);

        _transport.StartReceive(OnMessageReceived, _cts.Token);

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

        if (_config.BootstrapPeers.Count > 0)
        {
            _ = Task.Run(async () =>
            {
                foreach (var peer in _config.BootstrapPeers)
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
        }
        else
        {
            _logger.LogWarning("No bootstrap peers configured. Using LAN discovery only. To connect to remote peers, add --bootstrap <ip:port>.");
        }

        if (_enableTunAdapter)
        {
            _tunStartTask = Task.Run(async () =>
            {
                try
                {
                    await StartTunAdapter();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "TUN adapter start failed");
                }
            }, _cts.Token);
        }
        else
        {
            _logger.LogInformation("TUN adapter disabled for headless operation");
        }

        if (_config.EnableChat)
        {
            _chatService = new Features.ChatService(this, _logger);
            _chatService.OnMessageReceived += OnChatMessageReceived;
            _chatService.OnTypingReceived += (senderKey, text) =>
            {
                var ip = senderKey;
                _ = BroadcastEvent?.Invoke("typing", new { ip, name = _contactStore.GetDisplayName("", ip), channelId = text });
            };
        }
        if (_config.EnableFileSharing)
            _fileService = new Features.FileShareService(this, _logger);

        _dhtRefreshTask = Task.Run(() => DhtRefreshLoopAsync(), _cts.Token);
        _pexBroadcastTask = Task.Run(() => PexBroadcastLoopAsync(), _cts.Token);
        _connectionMaintenanceTask = Task.Run(() => ConnectionMaintenanceLoopAsync(), _cts.Token);
        _networkDiscoveryTask = Task.Run(() => NetworkDiscoveryLoopAsync(), _cts.Token);
        _qosMonitorTask = Task.Run(() => QosMonitorLoopAsync(), _cts.Token);

        _logger.LogInformation("VPN Node started successfully");
        return Task.CompletedTask;
    }

    private void OnChatMessageReceived(Features.ChatMessage msg)
    {
        // Channel messages are broadcast in the form "[channelId] text".
        // Re-broadcast them to the UI as channel_message events so remote
        // messages appear in the correct channel.
        const string prefix = "[";
        if (msg.Text.StartsWith(prefix) && msg.Text.Length > 1)
        {
            var closeIdx = msg.Text.IndexOf(']');
            if (closeIdx > 1)
            {
                var channelId = msg.Text[1..closeIdx];
                var body = closeIdx + 1 < msg.Text.Length ? msg.Text[(closeIdx + 1)..].TrimStart() : "";
                var senderDisplayName = _contactStore.GetDisplayName("", msg.SenderIp);
                _ = BroadcastEvent?.Invoke("channel_message", new
                {
                    id = Guid.NewGuid().ToString("N")[..8],
                    channel = channelId,
                    sender = msg.SenderIp,
                    senderName = senderDisplayName,
                    text = body,
                    timestamp = msg.Timestamp
                });
                return;
            }
        }

        // Plain chat message (no channel prefix) — surface as a generic chat event.
        var plainSenderName = _contactStore.GetDisplayName("", msg.SenderIp);
        _ = BroadcastEvent?.Invoke("chat_message", new
        {
            sender = msg.SenderIp,
            senderName = plainSenderName,
            text = msg.Text,
            timestamp = msg.Timestamp
        });
    }

    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _stopStarted, 1) != 0)
            return;

        _logger.LogInformation("Stopping node...");
        _cts.Cancel();

        // Wait for adapter creation to finish before disposing its native handles.
        await ObserveShutdownTaskAsync(_tunStartTask, "TUN startup");

        if (_tun != null)
        {
            try
            {
                await _tun.StopAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to stop TUN adapter cleanly");
            }
        }

        _transport.Dispose();
        _natTraversal?.Dispose();
        _lanDiscovery?.Dispose();

        lock (_connLock)
        {
            foreach (var conn in _connections.Values)
                conn.Dispose();
            _connections.Clear();
        }

        await ObserveShutdownTaskAsync(_dhtRefreshTask, "DHT refresh");
        await ObserveShutdownTaskAsync(_pexBroadcastTask, "PEX broadcast");
        await ObserveShutdownTaskAsync(_connectionMaintenanceTask, "connection maintenance");
        await ObserveShutdownTaskAsync(_networkDiscoveryTask, "network discovery");
        await ObserveShutdownTaskAsync(_qosMonitorTask, "QoS monitor");
    }

    private async Task ObserveShutdownTaskAsync(Task? task, string operation)
    {
        if (task == null)
            return;

        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            // Expected when the node is stopped.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Background operation {Operation} ended with an error", operation);
        }
    }

    public async Task JoinNetworkAsync(string networkName, CancellationToken ct = default)
    {
        _logger.LogInformation("Joining network: {Network}", networkName);
        var targetId = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(networkName));
        await _dht.FindNodeAsync(targetId, ct);
    }

    private bool IsRateLimited(string ip)
    {
        var now = Environment.TickCount64;
        var entry = _rateLimiter.AddOrUpdate(ip,
            _ => (1, now),
            (_, existing) =>
            {
                if (now - existing.WindowStartMs > 1000)
                    return (1, now);
                return (existing.Count + 1, existing.WindowStartMs);
            });
        return entry.Count > MaxMessagesPerIpPerSecond;
    }

    public async Task SendDataAsync(string virtualIp, byte[] data, CancellationToken ct = default)
    {
        string? nodeIdKey;
        lock (_connLock)
        {
            _ipToNodeId.TryGetValue(virtualIp, out nodeIdKey);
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
            msg[0] = Constants.MsgVpnData;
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

    public async Task SendMessageToPeerAsync(IPEndPoint endpoint, byte[] data, CancellationToken ct = default)
    {
        await _transport.SendAsync(endpoint, data, ct);
        Interlocked.Add(ref _bytesSent, data.Length);
        Interlocked.Increment(ref _packetsSent);
    }

    public async Task BroadcastMessageAsync(byte[] data, CancellationToken ct = default)
    {
        PeerConnection[] snapshot;
        lock (_connLock)
        {
            snapshot = _connections.Values.ToArray();
        }

        var tasks = new List<Task>(snapshot.Length);
        foreach (var conn in snapshot)
        {
            tasks.Add(SendToPeerSafe(conn, data, ct));
        }
        await Task.WhenAll(tasks);
    }

    private async Task SendToPeerSafe(PeerConnection conn, byte[] data, CancellationToken ct)
    {
        try
        {
            await _transport.SendAsync(conn.Record.Endpoint, data, ct);
            Interlocked.Add(ref _bytesSent, data.Length);
            Interlocked.Increment(ref _packetsSent);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send data to peer {Endpoint}", conn.Record.Endpoint);
        }
    }

    private async Task StartTunAdapter()
    {
        try
        {
            _tun = new WintunAdapter(
                $"P2PVPN-{_config.NetworkName}",
                VirtualIp,
                Constants.SubnetMask,
                _config.Mtu,
                _logger);

            _tun.PacketReceived += async packet =>
            {
                if (packet.Length < Constants.MinIpHeaderSize) return;
                var packetArray = packet.ToArray();
                var destIp = ExtractDestIp(packetArray);
                if (destIp != null && _ipPool.IsInSubnet(destIp))
                    await RoutePacketAsync(packetArray, destIp);
            };

            await _tun.StartAsync(_cts.Token);
            _logger.LogInformation("Wintun adapter started: {Ip}", VirtualIp);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start Wintun adapter");
            throw;
        }
    }

    private async Task RoutePacketAsync(byte[] packet, string destIp)
    {
        string? targetNodeIdKey;
        lock (_connLock)
        {
            _ipToNodeId.TryGetValue(destIp, out targetNodeIdKey);
        }

        if (targetNodeIdKey == null) return;

        CipherSession? session = null;
        lock (_connLock)
        {
            _cipherSessions.TryGetValue(targetNodeIdKey, out session);
        }

        if (session != null)
        {
            var encrypted = session.Encrypt(packet);
            var msg = new byte[1 + encrypted.Length];
            msg[0] = Constants.MsgVpnData;
            encrypted.CopyTo(msg.AsSpan(1));

            var nodeId = Convert.FromHexString(targetNodeIdKey);
            var record = _dht.FindNodeRecord(nodeId);
            if (record != null)
                await _transport.SendAsync(record.Endpoint, msg, _cts.Token);
        }
    }

    private async ValueTask OnMessageReceived(IPEndPoint remote, byte[] data)
    {
        if (data.Length < 2) return;

        var remoteKey = remote.ToString();
        if (IsRateLimited(remoteKey))
        {
            _logger.LogDebug("Rate limited messages from {Remote}", remote);
            return;
        }

        Interlocked.Add(ref _bytesReceived, data.Length);
        Interlocked.Increment(ref _packetsReceived);

        UpdatePeerActivity(remote);

        var type = data[0];
        var payload = data[1..];

        switch (type)
        {
            case Constants.MsgDht:
                await _dht.HandleMessageAsync(remote, payload);
                UpdateConnectionNodeIds(remote);
                break;
            case Constants.MsgPex: await _pex.HandleMessageAsync(remote, payload); break;
            case Constants.MsgVpnData: await HandleVpnDataAsync(remote, payload); break;
            case Constants.MsgChat: _chatService?.HandleMessage(data); break;
            case Constants.MsgFileAnnounce:
            case Constants.MsgFileChunk:
            case Constants.MsgFileDone: _fileService?.HandleMessage(data, remote.ToString()); break;
            case Constants.MsgHandshakeInit: await HandleHandshakeInitAsync(remote, payload); break;
            case Constants.MsgHandshakeResponse: await HandleHandshakeResponseAsync(remote, payload); break;
            case Constants.MsgNatPing: HandleNatPing(remote, payload); break;
            case Constants.MsgNatPong: HandleNatPong(remote, payload); break;
            case Constants.MsgTyping: HandleTyping(remote, payload); break;
            case Constants.MsgEdit: HandleEdit(remote, payload); break;
            case Constants.MsgDelete: HandleDelete(remote, payload); break;
        }
    }

    private async Task HandleVpnDataAsync(IPEndPoint remote, byte[] encrypted)
    {
        CipherSession? session = null;
        var remoteKey = remote.ToString();

        lock (_connLock)
        {
            _endpointToSession.TryGetValue(remoteKey, out session);
        }

        if (session == null) return;

        try
        {
            var plaintext = session.Decrypt(encrypted);
            if (_tun != null)
                await _tun.WritePacketAsync(plaintext, _cts.Token);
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

        // The initiator's public key is the first 64 bytes of the payload — this is
        // the peer's identity, and SHA-256(publicKey) is its NodeId.
        var remotePublicKey = payload.Length >= 64 ? payload[..64] : handshake.LocalPublicKey;
        var remoteNodeId = SHA256.HashData(remotePublicKey);
        var key = Convert.ToHexString(remoteNodeId);
        var remoteKey = remote.ToString();

        // Persist the peer's public key in the routing table so we can later
        // initiate a handshake back to it (the initiator needs the public key).
        var existing = _dht.FindNodeRecord(remoteNodeId);
        if (existing != null)
        {
            var updated = existing with { PublicKey = remotePublicKey.ToArray() };
            _dht.AddOrUpdatePeer(updated);
        }

        lock (_connLock)
        {
            _cipherSessions[key] = session;
            _endpointToSession[remoteKey] = session;
        }

        var msg = new byte[1 + response.Length];
        msg[0] = Constants.MsgHandshakeResponse;
        response.CopyTo(msg, 1);
        await _transport.SendAsync(remote, msg, _cts.Token);

        _logger.LogInformation("Handshake completed with {Remote} ({NodeId})", remote, key[..8]);
        Interlocked.Increment(ref _handshakeCount);
    }

    private Task HandleHandshakeResponseAsync(IPEndPoint remote, byte[] payload)
    {
        NoiseHandshake? handshake = null;
        string? peerKey = null;

        lock (_pendingHandshakeLock)
        {
            if (_pendingHandshake != null)
            {
                handshake = _pendingHandshake;
                peerKey = _pendingHandshakePeerKey;
            }
        }

        if (handshake == null) return Task.CompletedTask;

        handshake.CompleteInitiator(payload);
        var session = CipherSession.FromSharedSecret(handshake.GetSharedSecret(), true);
        var remoteKey = remote.ToString();

        // The responder's public key is the first 64 bytes of its message.
        var responderPublicKey = payload.Length >= 64 ? payload[..64] : null;

        // The pending handshake is keyed by the responder's endpoint. Resolve the
        // peer's NodeId from the DHT so we can persist the public key and store
        // the session under the correct NodeId key.
        if (peerKey != null)
        {
            var peerRecord = _dht.GetKnownPeers()
                .FirstOrDefault(p => p.Endpoint.ToString() == peerKey);
            var nodeId = peerRecord?.NodeId;

            if (nodeId != null && responderPublicKey != null)
            {
                var existing = _dht.FindNodeRecord(nodeId);
                if (existing != null)
                {
                    var updated = existing with { PublicKey = responderPublicKey.ToArray() };
                    _dht.AddOrUpdatePeer(updated);
                }
            }

            lock (_connLock)
            {
                if (nodeId != null)
                {
                    var nodeIdHex = Convert.ToHexString(nodeId);
                    _cipherSessions[nodeIdHex] = session;
                }
                _cipherSessions[peerKey] = session;
                _endpointToSession[remoteKey] = session;
            }
        }

        _logger.LogInformation("Handshake response processed from {Remote}", remote);

        lock (_pendingHandshakeLock)
        {
            _pendingHandshake = null;
            _pendingHandshakePeerKey = null;
        }

        return Task.CompletedTask;
    }

    private NoiseHandshake? _pendingHandshake;
    private string? _pendingHandshakePeerKey;

    public async Task InitiateHandshakeAsync(IPEndPoint remote, byte[]? remotePublicKey = null, CancellationToken ct = default)
    {
        var handshake = new NoiseHandshake();
        var message = handshake.CreateInitiatorMessage(remotePublicKey);

        // Key the pending handshake by the responder's endpoint so the response
        // can be matched even before we know its NodeId/public key.
        var key = remote.ToString();

        lock (_pendingHandshakeLock)
        {
            _pendingHandshake = handshake;
            _pendingHandshakePeerKey = key;
        }

        var msg = new byte[1 + message.Length];
        msg[0] = Constants.MsgHandshakeInit;
        message.CopyTo(msg, 1);

        try
        {
            await _transport.SendAsync(remote, msg, ct);
        }
        finally
        {
            lock (_pendingHandshakeLock)
            {
                _pendingHandshake = null;
                _pendingHandshakePeerKey = null;
            }
        }

        _logger.LogInformation("Initiated handshake with {Remote}", remote);
    }

    public async Task DisconnectPeerAsync(string virtualIp, CancellationToken ct = default)
    {
        string? peerKey = null;
        PeerConnection? conn = null;

        lock (_connLock)
        {
            _ipToNodeId.TryGetValue(virtualIp, out peerKey);
            if (peerKey != null && _connections.TryGetValue(peerKey, out conn))
            {
                _ipToNodeId.Remove(virtualIp);
                _cipherSessions.Remove(peerKey);
                _connections.Remove(peerKey);
                _endpointToSession.Remove(conn.Record.Endpoint.ToString());
                _ipPool.ReleaseIp(Convert.FromHexString(peerKey));
            }
        }

        if (conn != null)
        {
            OnPeerDisconnected?.Invoke(conn.VirtualIp);
            _logger.LogInformation("Disconnected peer: {Ip}", virtualIp.MaskIp());
        }

        await Task.CompletedTask;
    }

    public IPEndPoint? ExternalEndpoint => _natTraversal?.ExternalEndpoint;
    public IPEndPoint? LocalEndpoint => _transport?.LocalEndpoint;
    public IReadOnlyList<string> GetKnownPeers() => _contactStore.GetContacts().Select(c => c.VirtualIp).ToList();

    private void HandleTyping(IPEndPoint remote, byte[] payload)
    {
        try
        {
            var text = System.Text.Encoding.UTF8.GetString(payload);
            var remoteKey = remote.ToString();
            _contactStore.GetOrCreateContact("", remoteKey);
            _chatService?.HandleTypingIndicator(remoteKey, text);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to handle typing indicator from {Remote}", remote);
        }
    }

    private void HandleEdit(IPEndPoint remote, byte[] payload)
    {
        try
        {
            var json = System.Text.Encoding.UTF8.GetString(payload);
            var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            var channelId = root.GetProperty("channelId").GetString() ?? "";
            var messageId = root.GetProperty("messageId").GetString() ?? "";
            var newText = root.GetProperty("text").GetString() ?? "";
            _channelStore.EditMessage(channelId, messageId, newText);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to handle message edit from {Remote}", remote);
        }
    }

    private void HandleDelete(IPEndPoint remote, byte[] payload)
    {
        try
        {
            var json = System.Text.Encoding.UTF8.GetString(payload);
            var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            var channelId = root.GetProperty("channelId").GetString() ?? "";
            var messageId = root.GetProperty("messageId").GetString() ?? "";
            _channelStore.DeleteMessage(channelId, messageId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to handle message deletion from {Remote}", remote);
        }
    }

    private void HandleNatPing(IPEndPoint remote, byte[] payload)
    {
        _logger.LogDebug("NAT ping from {Remote}", remote);
        _ = Task.Run(async () =>
        {
            var pong = new byte[1 + payload.Length];
            pong[0] = Constants.MsgNatPong;
            payload.CopyTo(pong, 1);
            try
            {
                await _transport.SendAsync(remote, pong, _cts.Token);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send NAT pong to {Remote}", remote);
            }
        });
    }

    private void HandleNatPong(IPEndPoint remote, byte[] payload)
    {
        PeerConnection? conn = null;
        lock (_connLock)
        {
            conn = _connections.Values.FirstOrDefault(c => c.Record.Endpoint.Equals(remote));
        }
        conn?.RecordPongReceived();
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
                try { await Task.Delay(Constants.ErrorRetryDelayMs, _cts.Token); } catch (OperationCanceledException) { break; } catch (Exception ex2) { _logger.LogWarning(ex2, "Failed to wait before retrying DHT refresh"); break; }
            }
        }
    }

    private async Task PexBroadcastLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var knownPeers = _dht.GetKnownPeers().ToList();
                knownPeers.Add(new NodeRecord
                {
                    NodeId = _nodeId,
                    Endpoint = new IPEndPoint(IPAddress.Loopback, _config.UdpPort),
                    PublicKey = _keys.PublicKey
                });
                await _pex.BroadcastAsync(knownPeers, _cts.Token);
                await Task.Delay(TimeSpan.FromSeconds(_config.PexIntervalSec), _cts.Token);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PEX broadcast error");
                try { await Task.Delay(Constants.ErrorRetryDelayMs, _cts.Token); } catch (OperationCanceledException) { break; } catch (Exception ex2) { _logger.LogWarning(ex2, "Failed to wait before retrying PEX broadcast"); break; }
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
                try { await Task.Delay(Constants.LongErrorRetryDelayMs, _cts.Token); } catch (OperationCanceledException) { break; } catch (Exception ex2) { _logger.LogWarning(ex2, "Failed to wait before retrying network discovery"); break; }
            }
        }
    }

    private void UpdatePeerActivity(IPEndPoint remote)
    {
        PeerConnection? conn = null;
        lock (_connLock)
        {
            conn = _connections.Values.FirstOrDefault(c => c.Record.Endpoint.Equals(remote));
        }
        if (conn != null)
        {
            conn.LastActivity = DateTime.UtcNow;
        }
    }

    private void UpdateConnectionNodeIds(IPEndPoint remote)
    {
        var dhtRecord = _dht.GetKnownPeers().FirstOrDefault(p =>
            p.Endpoint.Equals(remote) && p.NodeId.Any(b => b != 0));
        if (dhtRecord == null) return;

        lock (_connLock)
        {
            // Find connection with matching endpoint but zero (unknown) NodeId
            var conn = _connections.Values.FirstOrDefault(c =>
                c.Record.Endpoint.Equals(remote) && c.Record.NodeId.All(b => b == 0));
            if (conn == null) return;

            var oldKey = Convert.ToHexString(conn.Record.NodeId);
            var newKey = Convert.ToHexString(dhtRecord.NodeId);

            // Re-key the connection dictionary in place (no duplicate entries).
            _connections.Remove(oldKey);
            _cipherSessions.Remove(oldKey);
            _endpointToSession.Remove(oldKey);

            var updatedConn = new PeerConnection(dhtRecord, conn.VirtualIp)
            {
                LastActivity = conn.LastActivity
            };
            _connections[newKey] = updatedConn;
            _ipToNodeId[conn.VirtualIp] = newKey;

            _logger.LogInformation("Updated connection NodeId: {Old} -> {New}", oldKey[..8], newKey[..8]);
        }
    }

    private async Task QosMonitorLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), _cts.Token);
                PeerConnection[] peers;
                lock (_connLock) { peers = _connections.Values.ToArray(); }
                foreach (var conn in peers)
                {
                    if (!conn.IsAlive) continue;
                    try
                    {
                        conn.RecordPingSent();
                        var pingData = BitConverter.GetBytes(Environment.TickCount64);
                        var packet = new byte[1 + pingData.Length];
                        packet[0] = Constants.MsgNatPing;
                        pingData.CopyTo(packet, 1);
                        await _transport.SendAsync(conn.Record.Endpoint, packet, _cts.Token);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to send QoS ping to peer {Endpoint}", conn.Record.Endpoint);
                    }
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "QoS monitor error");
                try { await Task.Delay(Constants.ErrorRetryDelayMs, _cts.Token); } catch (OperationCanceledException) { break; } catch (Exception ex2) { _logger.LogWarning(ex2, "Failed to wait before retrying QoS monitor"); break; }
            }
        }
    }

    private async Task ConnectionMaintenanceLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Constants.ConnectionMaintenanceIntervalSec), _cts.Token);

                var peers = _dht.GetKnownPeers().Where(p => p.NodeId.Any(b => b != 0)).ToList();

                var newConnections = new List<(NodeRecord Peer, string PeerKey, string PeerIp, PeerConnection Conn)>();
                lock (_connLock)
                {
                    var currentCount = _connections.Count;
                    var maxPeers = _config.MaxPeers;
                    var seenNodeIds = new HashSet<string>(_connections.Keys);
                    var seenIps = new HashSet<string>(
                        _connections.Values.Select(c => c.Record.Endpoint.Address.ToString()));
                    foreach (var peer in peers)
                    {
                        if (currentCount >= maxPeers) break;
                        var peerKey = Convert.ToHexString(peer.NodeId);
                        if (seenNodeIds.Contains(peerKey)) continue;

                        // Skip duplicate IPs (same peer via different ports/interfaces)
                        var peerIpStr = peer.Endpoint.Address.ToString();
                        if (seenIps.Contains(peerIpStr)) continue;

                        var peerIp = _ipPool.AssignIp(peer.NodeId);
                        var conn = new PeerConnection(peer, peerIp);
                        _connections[peerKey] = conn;
                        _ipToNodeId[peerIp] = peerKey;
                        seenNodeIds.Add(peerKey);
                        seenIps.Add(peerIpStr);
                        currentCount++;
                        newConnections.Add((peer, peerKey, peerIp, conn));
                    }
                }

                foreach (var (peer, peerKey, peerIp, conn) in newConnections)
                {
                    _logger.LogInformation("New peer: {Peer} -> {Ip}", peer, peerIp.MaskIp());
                    _contactStore.GetOrCreateContact(peerKey, peerIp);
                    OnPeerConnected?.Invoke(conn);
                }

                var holePunchTasks = new List<Task>();
                foreach (var entry in newConnections)
                {
                    if (_natTraversal?.ExternalEndpoint != null && _natTraversal.ExternalEndpoint.Port != 0)
                    {
                        holePunchTasks.Add(TryHolePunch(entry.Peer));
                    }
                }
                if (holePunchTasks.Count > 0)
                    await Task.WhenAll(holePunchTasks);

                var handshakeTasks = new List<Task>();
                foreach (var entry in newConnections)
                {
                    handshakeTasks.Add(TryInitHandshake(entry.Peer));
                }
                if (handshakeTasks.Count > 0)
                    await Task.WhenAll(handshakeTasks);

                lock (_connLock)
                {
                    var stale = _connections.Where(kv => !kv.Value.IsAlive).Select(kv => kv.Key).ToList();
                    foreach (var pk in stale)
                    {
                        var conn = _connections[pk];
                        _ipToNodeId.Remove(conn.VirtualIp);
                        _cipherSessions.Remove(pk);
                        _endpointToSession.Remove(conn.Record.Endpoint.ToString());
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
                try { await Task.Delay(Constants.LongErrorRetryDelayMs, _cts.Token); } catch (OperationCanceledException) { break; } catch (Exception ex2) { _logger.LogWarning(ex2, "Failed to wait before retrying connection maintenance"); break; }
            }
        }
    }

    private async Task TryHolePunch(NodeRecord peer)
    {
        try
        {
            _logger.LogInformation("Attempting NAT hole punch to {Peer}", peer.Endpoint);
            var punched = await _natTraversal!.TryConnectAsync(_natTraversal.ExternalEndpoint!, peer.Endpoint, _cts.Token);
            if (punched)
                _logger.LogInformation("Hole punch succeeded with {Peer}", peer.Endpoint);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Hole punch attempt failed for {Peer}", peer.Endpoint);
        }
    }

    private async Task TryInitHandshake(NodeRecord peer)
    {
        var peerKey = Convert.ToHexString(peer.NodeId);
        PeerConnection? conn = null;
        lock (_connLock) { _connections.TryGetValue(peerKey, out conn); }
        if (conn == null) return;

        if (conn.HandshakeRetries >= conn.MaxHandshakeRetries)
        {
            _logger.LogDebug("Max handshake retries reached for {Peer}", peerKey[..8]);
            return;
        }

        try
        {
            // The responder's public key is learned from the handshake response,
            // so we don't need it up front. If we already know it (via PEX), pass
            // it along to speed up the first round trip.
            await InitiateHandshakeAsync(peer.Endpoint, peer.PublicKey, _cts.Token);
            conn.HandshakeRetries = 0;
        }
        catch (Exception ex)
        {
            conn.HandshakeRetries++;
            var delay = Math.Min(1000 * (int)Math.Pow(2, conn.HandshakeRetries - 1), 30000);
            _logger.LogDebug(ex, "Handshake attempt {Count}/{Max} failed for {Peer}, retry in {Delay}ms",
                conn.HandshakeRetries, conn.MaxHandshakeRetries, peerKey[..8], delay);
            try { await Task.Delay(delay, _cts.Token); } catch (OperationCanceledException) { } catch (Exception ex2) { _logger.LogWarning(ex2, "Failed to wait before retrying handshake for {Peer}", peerKey[..8]); }
            if (conn.HandshakeRetries < conn.MaxHandshakeRetries)
                _ = Task.Run(() => TryInitHandshake(peer), _cts.Token);
        }
    }

    private static string? ExtractDestIp(byte[] packet)
    {
        if (packet.Length < Constants.MinIpHeaderSize) return null;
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
