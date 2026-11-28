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
    private const byte HandshakeWireVersion = 1;
    private const int HandshakeIdLength = 16;
    private const int HandshakePublicKeyLength = 64;
    private const int HandshakePayloadLength = 1 + HandshakeIdLength + HandshakePublicKeyLength;

    private sealed class PendingHandshakeState : IDisposable
    {
        public string EndpointKey { get; }
        public byte[] ExpectedNodeId { get; }
        public byte[] HandshakeId { get; }
        public NoiseHandshake Handshake { get; } = new();
        public TaskCompletionSource<bool> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public object SyncRoot { get; } = new();
        public bool IsDisposed { get; private set; }

        public PendingHandshakeState(string endpointKey, byte[] expectedNodeId)
        {
            EndpointKey = endpointKey;
            ExpectedNodeId = expectedNodeId.ToArray();
            HandshakeId = RandomNumberGenerator.GetBytes(HandshakeIdLength);
        }

        public void Dispose()
        {
            lock (SyncRoot)
            {
                if (IsDisposed)
                    return;

                IsDisposed = true;
                Handshake.Dispose();
            }
        }
    }

    private readonly object _pendingHandshakeLock = new();
    private readonly Dictionary<string, PendingHandshakeState> _pendingHandshakes = new(StringComparer.Ordinal);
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

        // A public deterministic partition identifier, not a password or credential.
        var networkId = NetworkName.Hash(config.NetworkName);

        _transport = new UdpTransport(config.UdpPort, logger);
        _dht = new KademliaEngine(_nodeId, networkId, _transport, config, logger);
        _pex = new PexManager(_nodeId, networkId, _transport, logger);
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
        CancelPendingHandshakes();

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
        if (payload.Length != HandshakePayloadLength || payload[0] != HandshakeWireVersion)
        {
            _logger.LogWarning("Rejected malformed handshake-init from {Remote}", remote);
            return;
        }

        var peer = _dht.GetKnownPeers().FirstOrDefault(record => record.Endpoint.Equals(remote));
        if (peer == null || peer.NodeId.Length != 32 || peer.NodeId.All(value => value == 0))
        {
            _logger.LogWarning("Rejected handshake-init from undiscovered endpoint {Remote}", remote);
            return;
        }

        // Deterministic simultaneous-open rule: the lexicographically smaller
        // NodeID initiates. The larger NodeID only responds.
        if (_nodeId.AsSpan().SequenceCompareTo(peer.NodeId) <= 0)
        {
            _logger.LogDebug("Ignored non-authoritative handshake-init from {NodeId}", Convert.ToHexString(peer.NodeId)[..8]);
            return;
        }

        if (peer.PublicKey != null &&
            (peer.PublicKey.Length != HandshakePublicKeyLength ||
             !CryptographicOperations.FixedTimeEquals(SHA256.HashData(peer.PublicKey), peer.NodeId)))
        {
            _logger.LogWarning("Rejected peer record with an invalid long-term public key from {Remote}", remote);
            return;
        }

        var handshakeId = payload.AsSpan(1, HandshakeIdLength).ToArray();
        using var handshake = new NoiseHandshake();
        byte[] responseEphemeralKey;
        byte[] sharedSecret;

        try
        {
            responseEphemeralKey = handshake.ProcessInitiatorMessage(
                payload.AsSpan(1 + HandshakeIdLength, HandshakePublicKeyLength).ToArray());
            sharedSecret = handshake.GetSharedSecret();
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Rejected invalid handshake-init from {Remote}", remote);
            return;
        }

        var session = CipherSession.FromSharedSecret(sharedSecret, initiator: false);
        var nodeIdKey = Convert.ToHexString(peer.NodeId);
        var endpointKey = remote.ToString();

        lock (_connLock)
        {
            _cipherSessions[nodeIdKey] = session;
            _endpointToSession[endpointKey] = session;
        }

        var responsePayload = new byte[HandshakePayloadLength];
        responsePayload[0] = HandshakeWireVersion;
        handshakeId.CopyTo(responsePayload, 1);
        responseEphemeralKey.CopyTo(responsePayload, 1 + HandshakeIdLength);

        var packet = new byte[1 + responsePayload.Length];
        packet[0] = Constants.MsgHandshakeResponse;
        responsePayload.CopyTo(packet, 1);

        try
        {
            await _transport.SendAsync(remote, packet, _cts.Token);
        }
        catch
        {
            lock (_connLock)
            {
                if (_endpointToSession.TryGetValue(endpointKey, out var current) && ReferenceEquals(current, session))
                    _endpointToSession.Remove(endpointKey);
                if (_cipherSessions.TryGetValue(nodeIdKey, out current) && ReferenceEquals(current, session))
                    _cipherSessions.Remove(nodeIdKey);
            }
            throw;
        }

        _logger.LogInformation("Handshake response sent to {Remote} ({NodeId})", remote, nodeIdKey[..8]);
        Interlocked.Increment(ref _handshakeCount);
    }

    private Task HandleHandshakeResponseAsync(IPEndPoint remote, byte[] payload)
    {
        if (payload.Length != HandshakePayloadLength || payload[0] != HandshakeWireVersion)
        {
            _logger.LogWarning("Rejected malformed handshake-response from {Remote}", remote);
            return Task.CompletedTask;
        }

        var endpointKey = remote.ToString();
        PendingHandshakeState? pending;

        lock (_pendingHandshakeLock)
            _pendingHandshakes.TryGetValue(endpointKey, out pending);

        if (pending == null)
        {
            _logger.LogDebug("Ignored unsolicited handshake-response from {Remote}", remote);
            return Task.CompletedTask;
        }

        lock (pending.SyncRoot)
        {
            if (pending.IsDisposed || pending.Completion.Task.IsCompleted)
                return Task.CompletedTask;

            var responseId = payload.AsSpan(1, HandshakeIdLength);
            if (!CryptographicOperations.FixedTimeEquals(responseId, pending.HandshakeId))
            {
                _logger.LogDebug("Ignored stale or mismatched handshake-response from {Remote}", remote);
                return Task.CompletedTask;
            }

            try
            {
                pending.Handshake.CompleteInitiator(
                    payload.AsSpan(1 + HandshakeIdLength, HandshakePublicKeyLength).ToArray());

                var sharedSecret = pending.Handshake.GetSharedSecret();
                var session = CipherSession.FromSharedSecret(sharedSecret, initiator: true);
                var nodeIdKey = Convert.ToHexString(pending.ExpectedNodeId);

                lock (_connLock)
                {
                    _cipherSessions[nodeIdKey] = session;
                    _endpointToSession[endpointKey] = session;
                }

                pending.Completion.TrySetResult(true);
            }
            catch (Exception ex) when (ex is CryptographicException or ArgumentException or InvalidOperationException)
            {
                _logger.LogWarning(ex, "Failed to complete handshake with {Remote}", remote);
                pending.Completion.TrySetCanceled();
                return Task.CompletedTask;
            }
        }

        _logger.LogInformation("Handshake completed as initiator with {Remote}", remote);
        Interlocked.Increment(ref _handshakeCount);
        return Task.CompletedTask;
    }

    public async Task InitiateHandshakeAsync(
        IPEndPoint remote,
        byte[]? remotePublicKey = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _cts.Token.ThrowIfCancellationRequested();

        var endpointKey = remote.ToString();
        var peer = _dht.GetKnownPeers().FirstOrDefault(record => record.Endpoint.Equals(remote));
        if (peer == null || peer.NodeId.Length != 32 || peer.NodeId.All(value => value == 0))
            throw new InvalidOperationException($"No discovered DHT identity is available for endpoint {remote}.");

        if (remotePublicKey != null &&
            (remotePublicKey.Length != HandshakePublicKeyLength ||
             !CryptographicOperations.FixedTimeEquals(SHA256.HashData(remotePublicKey), peer.NodeId)))
        {
            throw new CryptographicException("The supplied long-term public key does not match the discovered NodeID.");
        }

        // Only the smaller NodeID initiates. The other peer waits for the inbound
        // handshake-init, eliminating competing sessions during simultaneous open.
        if (_nodeId.AsSpan().SequenceCompareTo(peer.NodeId) >= 0)
        {
            _logger.LogDebug("Waiting for peer {NodeId} to initiate the handshake", Convert.ToHexString(peer.NodeId)[..8]);
            return;
        }

        lock (_connLock)
        {
            if (_endpointToSession.ContainsKey(endpointKey))
                return;
        }

        PendingHandshakeState pending;
        var isOwner = false;

        lock (_pendingHandshakeLock)
        {
            if (_pendingHandshakes.TryGetValue(endpointKey, out var existing) &&
                !existing.Completion.Task.IsCompleted)
            {
                if (!existing.ExpectedNodeId.AsSpan().SequenceEqual(peer.NodeId))
                    throw new InvalidOperationException($"Endpoint {remote} changed NodeID while a handshake was pending.");

                pending = existing;
            }
            else
            {
                pending = new PendingHandshakeState(endpointKey, peer.NodeId);
                _pendingHandshakes[endpointKey] = pending;
                isOwner = true;
            }
        }

        if (!isOwner)
        {
            using var joinCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
            await pending.Completion.Task.WaitAsync(joinCts.Token);
            return;
        }

        var timeoutMs = Math.Clamp(_config.DhtTimeoutMs, 1000, 15000);
        using var timeoutCts = new CancellationTokenSource(timeoutMs);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token, timeoutCts.Token);

        try
        {
            var ephemeralKey = pending.Handshake.CreateInitiatorMessage();
            var payload = new byte[HandshakePayloadLength];
            payload[0] = HandshakeWireVersion;
            pending.HandshakeId.CopyTo(payload, 1);
            ephemeralKey.CopyTo(payload, 1 + HandshakeIdLength);

            var packet = new byte[1 + payload.Length];
            packet[0] = Constants.MsgHandshakeInit;
            payload.CopyTo(packet, 1);

            await _transport.SendAsync(remote, packet, linkedCts.Token);
            await pending.Completion.Task.WaitAsync(linkedCts.Token);

            _logger.LogInformation("Handshake completed with {Remote}", remote);
        }
        catch (OperationCanceledException) when (
            timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested && !_cts.IsCancellationRequested)
        {
            pending.Completion.TrySetCanceled();
            throw new TimeoutException($"Handshake with {remote} timed out after {timeoutMs} ms.");
        }
        catch
        {
            pending.Completion.TrySetCanceled();
            throw;
        }
        finally
        {
            lock (_pendingHandshakeLock)
            {
                if (_pendingHandshakes.TryGetValue(endpointKey, out var current) && ReferenceEquals(current, pending))
                    _pendingHandshakes.Remove(endpointKey);
            }

            pending.Dispose();
        }
    }

    private void CancelPendingHandshakes()
    {
        PendingHandshakeState[] pending;

        lock (_pendingHandshakeLock)
            pending = _pendingHandshakes.Values.ToArray();

        foreach (var state in pending)
            state.Completion.TrySetCanceled();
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
                // Advertise only reachable peer records learned from the DHT.
                // A loopback endpoint is local to this process and must never be
                // published as this node's Internet-facing candidate.
                var knownPeers = _dht.GetKnownPeers().ToList();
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
