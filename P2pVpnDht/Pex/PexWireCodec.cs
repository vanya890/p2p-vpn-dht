using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using P2pVpnDht.Core;
using P2pVpnDht.Dht;

namespace P2pVpnDht.Pex;

/// <summary>
/// Strict codec for peer-exchange payloads.
/// Payload: [networkId:32][count:2 BE][nodeId:32][address:16][port:2 BE][lastSeen:4 BE][keyFlag:1][publicKey:64?].
/// IPv4 endpoints use the IPv4-mapped IPv6 representation in the 16-byte address field.
/// </summary>
public static class PexWireCodec
{
    public const int NetworkIdLength = 32;
    public const int CountLength = 2;
    public const int HeaderLength = NetworkIdLength + CountLength;
    public const int NodeIdLength = 32;
    public const int AddressLength = 16;
    public const int FixedEntryLength = NodeIdLength + AddressLength + 2 + 4 + 1;
    public const int PublicKeyLength = 64;
    public const int MaxPeerEntries = 512;

    public static byte[] SerializePeerList(IReadOnlyList<NodeRecord> peers, byte[] networkId)
    {
        ArgumentNullException.ThrowIfNull(peers);
        ArgumentNullException.ThrowIfNull(networkId);
        if (networkId.Length != NetworkIdLength || IsZeroNetworkId(networkId))
            throw new ArgumentException("NetworkId must be a non-zero 32-byte SHA-256 digest.", nameof(networkId));

        var validPeers = peers
            .Where(IsSerializable)
            .Take(MaxPeerEntries)
            .ToArray();

        var payloadLength = HeaderLength + validPeers.Sum(peer =>
            FixedEntryLength + (IsValidPublicKey(peer) ? PublicKeyLength : 0));

        var payload = new byte[payloadLength];
        networkId.CopyTo(payload, 0);
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(NetworkIdLength, CountLength), (ushort)validPeers.Length);

        var offset = HeaderLength;
        foreach (var peer in validPeers)
        {
            peer.NodeId.CopyTo(payload, offset);
            offset += NodeIdLength;

            WriteAddress(peer.Endpoint.Address, payload.AsSpan(offset, AddressLength));
            offset += AddressLength;

            BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(offset, 2), (ushort)peer.Endpoint.Port);
            offset += 2;

            var unixTime = new DateTimeOffset(peer.LastSeen.ToUniversalTime()).ToUnixTimeSeconds();
            var safeUnixTime = (uint)Math.Clamp(unixTime, 0, uint.MaxValue);
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(offset, 4), safeUnixTime);
            offset += 4;

            if (IsValidPublicKey(peer))
            {
                payload[offset++] = 1;
                peer.PublicKey!.CopyTo(payload, offset);
                offset += PublicKeyLength;
            }
            else
            {
                payload[offset++] = 0;
            }
        }

        return payload;
    }

    public static bool TryDeserializePeerList(
        ReadOnlySpan<byte> payload,
        ReadOnlySpan<byte> expectedNetworkId,
        out IReadOnlyList<NodeRecord> peers)
    {
        peers = Array.Empty<NodeRecord>();

        if (expectedNetworkId.Length != NetworkIdLength ||
            IsZeroNetworkId(expectedNetworkId) ||
            payload.Length < HeaderLength)
        {
            return false;
        }

        if (!CryptographicOperations.FixedTimeEquals(payload[..NetworkIdLength], expectedNetworkId))
            return false;

        var count = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(NetworkIdLength, CountLength));
        if (count > MaxPeerEntries)
            return false;

        var parsed = new List<NodeRecord>(count);
        var offset = HeaderLength;

        for (var index = 0; index < count; index++)
        {
            if (payload.Length - offset < FixedEntryLength)
                return false;

            var nodeId = payload.Slice(offset, NodeIdLength).ToArray();
            offset += NodeIdLength;

            var address = ReadAddress(payload.Slice(offset, AddressLength));
            offset += AddressLength;

            var port = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(offset, 2));
            offset += 2;

            var lastSeenSeconds = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(offset, 4));
            offset += 4;

            var keyFlag = payload[offset++];
            if (keyFlag > 1)
                return false;

            byte[]? publicKey = null;
            if (keyFlag == 1)
            {
                if (payload.Length - offset < PublicKeyLength)
                    return false;

                publicKey = payload.Slice(offset, PublicKeyLength).ToArray();
                offset += PublicKeyLength;

                if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(publicKey), nodeId))
                    return false;
            }

            if (IsZeroNodeId(nodeId) ||
                address.Equals(IPAddress.Any) ||
                address.Equals(IPAddress.IPv6Any) ||
                port == 0)
            {
                return false;
            }

            DateTime lastSeen;
            try
            {
                lastSeen = DateTimeOffset.FromUnixTimeSeconds(lastSeenSeconds).UtcDateTime;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }

            parsed.Add(new NodeRecord
            {
                NodeId = nodeId,
                Endpoint = new IPEndPoint(address, port),
                LastSeen = lastSeen,
                PublicKey = publicKey
            });
        }

        if (offset != payload.Length)
            return false;

        peers = parsed;
        return true;
    }

    private static bool IsSerializable(NodeRecord peer)
    {
        return peer.NodeId.Length == NodeIdLength &&
               !IsZeroNodeId(peer.NodeId) &&
               peer.Endpoint.Port is >= 1 and <= 65535 &&
               peer.Endpoint.Address.AddressFamily is
                   System.Net.Sockets.AddressFamily.InterNetwork or
                   System.Net.Sockets.AddressFamily.InterNetworkV6;
    }

    private static bool IsValidPublicKey(NodeRecord peer)
    {
        return peer.PublicKey is { Length: PublicKeyLength } &&
               CryptographicOperations.FixedTimeEquals(SHA256.HashData(peer.PublicKey), peer.NodeId);
    }

    private static void WriteAddress(IPAddress address, Span<byte> destination)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            address = address.MapToIPv6();

        var bytes = address.GetAddressBytes();
        if (bytes.Length != AddressLength)
            throw new ArgumentException("Only IPv4 and IPv6 endpoints are supported.", nameof(address));

        bytes.CopyTo(destination);
    }

    private static IPAddress ReadAddress(ReadOnlySpan<byte> bytes)
    {
        var address = new IPAddress(bytes);
        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
    }

    private static bool IsZeroNetworkId(ReadOnlySpan<byte> networkId)
    {
        foreach (var value in networkId)
        {
            if (value != 0)
                return false;
        }

        return true;
    }

    private static bool IsZeroNodeId(ReadOnlySpan<byte> nodeId)
    {
        if (nodeId.Length != NodeIdLength)
            return false;

        foreach (var value in nodeId)
        {
            if (value != 0)
                return false;
        }

        return true;
    }
}
