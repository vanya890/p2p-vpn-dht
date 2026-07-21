using System.Text.Json;
using P2pVpnDht.Core;

namespace P2pVpnDht.Bridge;

public sealed class DataProviders
{
    private readonly Node _node;
    private readonly JsonSerializerOptions _jsonOptions;

    public DataProviders(Node node, JsonSerializerOptions jsonOptions)
    {
        _node = node;
        _jsonOptions = jsonOptions;
    }

    public object GetStatus() => new
    {
        nodeId = _node.NodeIdHex,
        virtualIp = _node.VirtualIp,
        network = _node.Config.NetworkName,
        peerCount = _node.PeerCount,
        dhtCount = _node.Dht.PeerCount,
        udpPort = _node.Config.UdpPort
    };

    public object GetPeers() => _node.Connections
        .Where(kv => kv.Value.Record.NodeId.Any(b => b != 0))
        .Select(kv => new
    {
        nodeId = Convert.ToHexString(kv.Value.Record.NodeId)[..Constants.NodeIdDisplayLength],
        virtualIp = kv.Value.VirtualIp,
        endpoint = kv.Value.Record.Endpoint.ToString(),
        isAlive = kv.Value.IsAlive,
        connectedAt = kv.Value.ConnectedAt,
        latencyMs = kv.Value.LastLatencyMs,
        jitterMs = kv.Value.JitterMs,
        packetLoss = kv.Value.PacketLossPercent
    }).ToList();

    public object GetConfig() => new
    {
        _node.Config.NetworkName,
        _node.Config.UdpPort,
        _node.Config.Mtu,
        _node.Config.DebugLogging,
        bootstrapPeers = _node.Config.BootstrapPeers.ToList()
    };

    public object GetDhtInfo() => new
    {
        totalPeers = _node.Dht.PeerCount,
        peers = _node.Dht.GetKnownPeers().Select(p => new
        {
            nodeId = Convert.ToHexString(p.NodeId)[..Constants.NodeIdDisplayLength],
            endpoint = p.Endpoint.ToString(),
            isAlive = p.IsAlive,
            lastSeen = p.LastSeen
        }).ToList()
    };

    public object GetStats() => new
    {
        bytesSent = _node.BytesSent,
        bytesReceived = _node.BytesReceived,
        packetsSent = _node.PacketsSent,
        packetsReceived = _node.PacketsReceived,
        handshakeCount = _node.HandshakeCount,
        uptime = (long)_node.Uptime.TotalSeconds,
        externalEndpoint = _node.ExternalEndpoint?.ToString()
    };

    public object GetKnownNetworks() => new
    {
        networks = _node.NetworkStore.Networks.ToList()
    };

    public object GetSettings() => new
    {
        displayName = _node.ContactStore.MyProfile.DisplayName,
        username = _node.ContactStore.MyProfile.DisplayName,
        avatarColor = _node.ContactStore.MyProfile.AvatarColor,
        statusText = _node.ContactStore.MyProfile.StatusText,
        statusEmoji = _node.ContactStore.MyProfile.StatusEmoji,
        userStatus = _node.ContactStore.MyProfile.UserStatus,
        nodeId = _node.NodeIdHex,
        virtualIp = _node.VirtualIp,
        network = _node.Config.NetworkName,
        udpPort = _node.Config.UdpPort,
        mtu = _node.Config.Mtu,
        enableChat = _node.Config.EnableChat,
        enableFileSharing = _node.Config.EnableFileSharing,
        enableNatTraversal = _node.Config.EnableNatTraversal,
        enableEncryption = _node.Config.EnableEncryption,
        dhtRefreshInterval = _node.Config.DhtRefreshIntervalSec,
        pexInterval = _node.Config.PexIntervalSec,
        maxPeers = _node.Config.MaxPeers,
        debugLogging = _node.Config.DebugLogging
    };

    public object GetDhtDetail() => new
    {
        peerCount = _node.Dht.PeerCount,
        connections = _node.PeerCount,
        activeConnections = _node.Connections.Values.Count(c => c.IsAlive),
        bytesSent = _node.BytesSent,
        bytesReceived = _node.BytesReceived,
        packetsSent = _node.PacketsSent,
        packetsReceived = _node.PacketsReceived,
        uptime = (long)_node.Uptime.TotalSeconds,
        virtualIp = _node.VirtualIp,
        nodeId = _node.NodeIdHex,
        network = _node.Config.NetworkName,
        udpPort = _node.Config.UdpPort,
        externalEndpoint = _node.ExternalEndpoint?.ToString(),
        peers = _node.Dht.GetKnownPeers().Select(p => new
        {
            nodeId = Convert.ToHexString(p.NodeId)[..16],
            endpoint = p.Endpoint.ToString(),
            isAlive = p.IsAlive,
            lastSeen = p.LastSeen
        }).ToList()
    };

    public string GetInviteCode()
    {
        var network = _node.Config.NetworkName;
        var endpoint = _node.ExternalEndpoint?.ToString() ?? $"127.0.0.1:{_node.Config.UdpPort}";
        var code = InviteFile.GenerateShareCode(network, endpoint);
        return JsonSerializer.Serialize(new { ok = true, code, network, endpoint }, _jsonOptions);
    }

    public object GetNetworkHealth() => new
    {
        nodeId = _node.NodeIdHex,
        virtualIp = _node.VirtualIp,
        network = _node.Config.NetworkName,
        uptime = (long)_node.Uptime.TotalSeconds,
        bytesSent = _node.BytesSent,
        bytesReceived = _node.BytesReceived,
        packetsSent = _node.PacketsSent,
        packetsReceived = _node.PacketsReceived,
        handshakeCount = _node.HandshakeCount,
        peerCount = _node.PeerCount,
        dhtCount = _node.Dht.PeerCount,
        activeConnections = _node.Connections.Values.Count(c => c.IsAlive),
        avgLatency = _node.Connections.Values.Where(c => c.IsAlive && c.LastLatencyMs > 0).Select(c => c.LastLatencyMs).DefaultIfEmpty(0).Average(),
        avgPacketLoss = _node.Connections.Values.Where(c => c.IsAlive).Select(c => c.PacketLossPercent).DefaultIfEmpty(0).Average(),
        externalEndpoint = _node.ExternalEndpoint?.ToString(),
        channels = _node.ChannelStore.GetChannels(_node.Config.NetworkName).Count,
        totalMessages = _node.ChannelStore.GetChannels(_node.Config.NetworkName)
            .Sum(ch => _node.ChannelStore.GetMessages(ch.Id, 9999).Count)
    };

    public object GetDmConversations()
    {
        var conversations = _node.ChannelStore.GetDmConversations();
        return new { conversations = conversations.Select(kv => new { ip = kv.Key, name = _node.ContactStore.GetDisplayName(kv.Key, kv.Key) }) };
    }

    public object GetUnread() => new { unread = _node.ChannelStore.GetAllUnread() };
}
