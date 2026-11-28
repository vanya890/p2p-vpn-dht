using System.Buffers.Binary;
using System.Net;
using P2pVpnDht.Core;

namespace P2pVpnDht.Dht;

/// <summary>
/// Strict codec for the Kademlia NODES payload.
/// Wire format: [count:2 BE][nodeId:32][address:16][port:2 BE] * count.
/// IPv4 addresses use four address bytes followed by twelve zero bytes;
/// IPv6 addresses use all sixteen bytes.
/// </summary>
public static class DhtWireCodec
{
    public const int NodeIdLength = 32;
    public const int AddressLength = 16;
    public const int EntryLength = NodeIdLength + AddressLength + 2;
    public const int HeaderLength = 2;

    public static byte[] SerializeNodeList(IReadOnlyList<NodeRecord> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);

        var validNodes = nodes.Where(node => !IsZeroNodeId(node.NodeId)).ToArray();
        if (validNodes.Length > Constants.DhtKBucketSize || validNodes.Length > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(nodes), "A DHT response cannot contain more than K nodes.");

        var payload = new byte[HeaderLength + validNodes.Length * EntryLength];
        BinaryPrimitives.WriteUInt16BigEndian(payload, (ushort)validNodes.Length);

        var offset = HeaderLength;
        foreach (var node in validNodes)
        {
            if (node.NodeId.Length != NodeIdLength)
                throw new ArgumentException("Every NodeId must be exactly 32 bytes.", nameof(nodes));
            if (node.Endpoint.Port is < 1 or > 65535)
                throw new ArgumentException("Every endpoint must have a valid non-zero UDP port.", nameof(nodes));

            node.NodeId.CopyTo(payload, offset);
            offset += NodeIdLength;

            WriteAddress(node.Endpoint.Address, payload.AsSpan(offset, AddressLength));
            offset += AddressLength;

            BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(offset, 2), (ushort)node.Endpoint.Port);
            offset += 2;
        }

        return payload;
    }

    public static bool TryDeserializeNodeList(ReadOnlySpan<byte> payload, out IReadOnlyList<NodeRecord> nodes)
    {
        nodes = Array.Empty<NodeRecord>();

        if (payload.Length < HeaderLength)
            return false;

        var count = BinaryPrimitives.ReadUInt16BigEndian(payload);
        if (count > Constants.DhtKBucketSize)
            return false;

        var expectedLength = HeaderLength + count * EntryLength;
        if (payload.Length != expectedLength)
            return false;

        var parsed = new List<NodeRecord>(count);
        var offset = HeaderLength;

        for (var index = 0; index < count; index++)
        {
            var nodeId = payload.Slice(offset, NodeIdLength).ToArray();
            offset += NodeIdLength;

            var address = ReadAddress(payload.Slice(offset, AddressLength));
            offset += AddressLength;

            var port = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(offset, 2));
            offset += 2;

            if (IsZeroNodeId(nodeId) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || port == 0)
                return false;

            parsed.Add(new NodeRecord
            {
                NodeId = nodeId,
                Endpoint = new IPEndPoint(address, port)
            });
        }

        nodes = parsed;
        return true;
    }

    private static void WriteAddress(IPAddress address, Span<byte> destination)
    {
        destination.Clear();

        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        var bytes = address.GetAddressBytes();
        if (bytes.Length == 4)
        {
            bytes.CopyTo(destination);
            return;
        }

        if (bytes.Length == AddressLength)
        {
            bytes.CopyTo(destination);
            return;
        }

        throw new ArgumentException("Only IPv4 and IPv6 endpoints are supported.", nameof(address));
    }

    private static IPAddress ReadAddress(ReadOnlySpan<byte> bytes)
    {
        var ipv4Padding = true;
        for (var index = 4; index < AddressLength; index++)
        {
            if (bytes[index] != 0)
            {
                ipv4Padding = false;
                break;
            }
        }

        return ipv4Padding ? new IPAddress(bytes[..4]) : new IPAddress(bytes);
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
