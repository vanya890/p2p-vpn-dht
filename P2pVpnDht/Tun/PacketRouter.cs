using System.Net;
using Microsoft.Extensions.Logging;

namespace P2pVpnDht.Tun;

/// <summary>
/// Маршрутизатор IP-пакетов между TUN адаптером и P2P сетью.
/// Определяет, куда отправить пакет — локальному пиру или в P2P сеть.
/// </summary>
public sealed class PacketRouter
{
    private readonly ILogger _logger;
    private readonly byte[] _myNodeId;
    private readonly IPAddress _myIp;
    private readonly IPAddress _networkAddress;
    private readonly IPAddress _broadcastAddress;
    private readonly Dictionary<IPAddress, byte[]> _peerIpToNodeId = new();
    private readonly Dictionary<string, IPAddress> _nodeIdToIp = new();
    private readonly object _lock = new();

    public event Action<IPAddress, ReadOnlyMemory<byte>>? PacketToSendToPeer;

    public PacketRouter(byte[] myNodeId, IPAddress myIp, ILogger logger)
    {
        _myNodeId = myNodeId;
        _myIp = myIp;
        _logger = logger;
        _networkAddress = GetNetworkAddress(myIp);
        _broadcastAddress = GetBroadcastAddress(myIp);
    }

    /// <summary>
    /// Регистрирует пира в таблице маршрутизации.
    /// </summary>
    public void RegisterPeer(byte[] nodeId, IPAddress ip)
    {
        lock (_lock)
        {
            _peerIpToNodeId[ip] = nodeId;
            _nodeIdToIp[Convert.ToHexString(nodeId)] = ip;
        }
        _logger.LogDebug("Registered peer: {Ip} (NodeID: {NodeId})", ip, Convert.ToHexString(nodeId)[..8]);
    }

    /// <summary>
    /// Обрабатывает входящий IP-пакет из TUN адаптера.
    /// Определяет destination и отправляет через P2P сеть.
    /// </summary>
    public void HandleOutboundPacket(ReadOnlyMemory<byte> packet)
    {
        if (packet.Length < 20) return; // Минимальный IP header

        var header = packet.Span;
        var version = (header[0] >> 4) & 0xF;
        if (version != 4) return; // Только IPv4

        var destIp = new IPAddress(header.Slice(16, 4).ToArray());

        // Не отправляем пакеты себе
        if (destIp.Equals(_myIp)) return;

        // Broadcast — отправляем всем пирам
        if (destIp.Equals(_broadcastAddress))
        {
            SendToAllPeers(packet);
            return;
        }

        // Проверяем, есть ли пир с таким IP
        lock (_lock)
        {
            if (_peerIpToNodeId.TryGetValue(destIp, out var nodeId))
            {
                PacketToSendToPeer?.Invoke(destIp, packet);
            }
            else
            {
                // Пир не найден — можно отправить ARP-запрос или дропнуть
                _logger.LogDebug("No route to {DestIp}, dropping packet", destIp);
            }
        }
    }

    /// <summary>
    /// Обрабатывает входящий пакет из P2P сети и отправляет в TUN адаптер.
    /// </summary>
    public void HandleInboundPacket(ReadOnlyMemory<byte> packet)
    {
        // Пакет уже расшифрован — отправляем в TUN
        // Вызывающий должен записать пакет в Wintun адаптер
    }

    /// <summary>
    /// Получает NodeID пира по его IP.
    /// </summary>
    public byte[]? GetPeerNodeId(IPAddress ip)
    {
        lock (_lock)
        {
            return _peerIpToNodeId.TryGetValue(ip, out var nodeId) ? nodeId : null;
        }
    }

    /// <summary>
    /// Получает IP пира по его NodeID.
    /// </summary>
    public IPAddress? GetPeerIp(byte[] nodeId)
    {
        lock (_lock)
        {
            return _nodeIdToIp.TryGetValue(Convert.ToHexString(nodeId), out var ip) ? ip : null;
        }
    }

    private static IPAddress GetNetworkAddress(IPAddress ip)
    {
        var bytes = ip.GetAddressBytes();
        bytes[3] = 0;
        return new IPAddress(bytes);
    }

    private static IPAddress GetBroadcastAddress(IPAddress ip)
    {
        var bytes = ip.GetAddressBytes();
        bytes[3] = 255;
        return new IPAddress(bytes);
    }

    private void SendToAllPeers(ReadOnlyMemory<byte> packet)
    {
        lock (_lock)
        {
            foreach (var (ip, _) in _peerIpToNodeId)
            {
                PacketToSendToPeer?.Invoke(ip, packet);
            }
        }
    }

    /// <summary>
    /// Удаляет пира из таблицы маршрутизации.
    /// </summary>
    public void UnregisterPeer(byte[] nodeId)
    {
        lock (_lock)
        {
            var key = Convert.ToHexString(nodeId);
            if (_nodeIdToIp.Remove(key, out var ip))
            {
                _peerIpToNodeId.Remove(ip);
            }
        }
    }
}
