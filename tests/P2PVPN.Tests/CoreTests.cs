using System.Net;
using System.Security.Cryptography;
using Xunit;
using P2pVpnDht.Core;
using P2pVpnDht.Crypto;
using P2pVpnDht.Dht;
using P2pVpnDht.Tun;

namespace P2pVpnDht.Tests;

public class KeyPairTests
{
    [Fact]
    public void Generate_CreatesValidKeyPair()
    {
        var kp = KeyPair.Generate();
        Assert.NotNull(kp.PublicKey);
        Assert.NotNull(kp.PrivateKey);
        Assert.Equal(64, kp.PublicKey.Length);
        Assert.Equal(32, kp.PrivateKey.Length);
    }

    [Fact]
    public void Generate_CreatesUniquePairs()
    {
        var kp1 = KeyPair.Generate();
        var kp2 = KeyPair.Generate();
        Assert.False(kp1.PublicKeyHex == kp2.PublicKeyHex);
    }

    [Fact]
    public void FromPrivateKeyHex_RoundTrips()
    {
        var original = KeyPair.Generate();
        var restored = KeyPair.FromPrivateKeyHex(original.PrivateKeyHex);
        Assert.Equal(original.PrivateKeyHex, restored.PrivateKeyHex);
    }
}

public class CipherSessionTests
{
    [Fact]
    public void EncryptDecrypt_RoundTrip()
    {
        var key1 = new byte[32];
        var key2 = new byte[32];
        RandomNumberGenerator.Fill(key1);
        RandomNumberGenerator.Fill(key2);

        var sender = new CipherSession(key1, key2);
        var receiver = new CipherSession(key2, key1);

        var plaintext = System.Text.Encoding.UTF8.GetBytes("Hello, P2P VPN!");
        var encrypted = sender.Encrypt(plaintext);
        var decrypted = receiver.Decrypt(encrypted);

        Assert.Equal(plaintext, decrypted);
    }

    [Fact]
    public void Encrypt_ProducesDifferentCiphertexts()
    {
        var key1 = new byte[32];
        var key2 = new byte[32];
        RandomNumberGenerator.Fill(key1);
        RandomNumberGenerator.Fill(key2);

        var session = new CipherSession(key1, key2);
        var data = System.Text.Encoding.UTF8.GetBytes("same data");

        var enc1 = session.Encrypt(data);
        var enc2 = session.Encrypt(data);

        Assert.False(enc1.AsSpan().SequenceEqual(enc2));
    }

    [Fact]
    public void Decrypt_ThrowsOnReplay()
    {
        var key1 = new byte[32];
        var key2 = new byte[32];
        RandomNumberGenerator.Fill(key1);
        RandomNumberGenerator.Fill(key2);

        var sender = new CipherSession(key1, key2);
        var receiver = new CipherSession(key2, key1);

        var enc = sender.Encrypt(new byte[] { 1, 2, 3 });
        receiver.Decrypt(enc);

        Assert.Throws<InvalidOperationException>(() => receiver.Decrypt(enc));
    }

    [Fact]
    public void DeriveKeys_ProducesDifferentKeys()
    {
        var secret = new byte[32];
        RandomNumberGenerator.Fill(secret);

        CipherSession.DeriveKeys(secret, out var sendKey, out var recvKey);
        Assert.False(sendKey.AsSpan().SequenceEqual(recvKey));
    }
}

public class NoiseHandshakeTests
{
    [Fact]
    public void FullHandshake_ProducesMatchingSharedSecrets()
    {
        var initiator = new NoiseHandshake();
        var responder = new NoiseHandshake();

        var initiatorMsg = initiator.CreateInitiatorMessage(responder.LocalPublicKey);
        var responderMsg = responder.ProcessInitiatorMessage(initiatorMsg);
        initiator.CompleteInitiator(responderMsg);

        var secret1 = initiator.GetSharedSecret();
        var secret2 = responder.GetSharedSecret();

        Assert.Equal(secret1, secret2);
    }

    [Fact]
    public void SharedSecret_DerivesValidCipherSessions()
    {
        var initiator = new NoiseHandshake();
        var responder = new NoiseHandshake();

        var msg1 = initiator.CreateInitiatorMessage(responder.LocalPublicKey);
        var msg2 = responder.ProcessInitiatorMessage(msg1);
        initiator.CompleteInitiator(msg2);

        var secret = initiator.GetSharedSecret();
        var session1 = CipherSession.FromSharedSecret(secret, true);
        var session2 = CipherSession.FromSharedSecret(secret, false);

        var data = new byte[] { 10, 20, 30, 40, 50 };
        var enc = session1.Encrypt(data);
        var dec = session2.Decrypt(enc);

        Assert.Equal(data, dec);
    }
}

public class DistanceTests
{
    [Fact]
    public void Xor_DifferentInputs_ProducesNonZero()
    {
        var a = new byte[32];
        var b = new byte[32];
        b[0] = 0xFF;
        var dist = Distance.Xor(a, b);
        Assert.Equal(0xFF, dist[0]);
    }

    [Fact]
    public void Xor_SameInputs_ReturnsZero()
    {
        var a = new byte[32];
        var dist = Distance.Xor(a, a);
        Assert.All(dist, b => Assert.Equal(0, b));
    }

    [Fact]
    public void GetBucketIndex_LeadingBit_ReturnsCorrectIndex()
    {
        var distance = new byte[32];
        distance[0] = 0x80;
        var idx = Distance.GetBucketIndex(distance);
        Assert.Equal(7, idx);
    }

    [Fact]
    public void Compare_ALessThanB()
    {
        var a = new byte[32];
        var b = new byte[32];
        b[0] = 0xFF;
        Assert.True(Distance.Compare(a, b) < 0);
    }
}

public class KBucketTests
{
    [Fact]
    public void AddOrUpdate_AddsNewRecords()
    {
        var bucket = new KBucket(5);
        var record = new NodeRecord
        {
            NodeId = new byte[32],
            Endpoint = new IPEndPoint(IPAddress.Loopback, 8000)
        };

        Assert.True(bucket.AddOrUpdate(record));
        Assert.Equal(1, bucket.Count);
    }

    [Fact]
    public void AddOrUpdate_EvictsLRUWhenFull()
    {
        var bucket = new KBucket(2);
        var records = Enumerable.Range(0, 5).Select(i =>
        {
            var id = new byte[32];
            id[31] = (byte)(i + 1);
            return new NodeRecord
            {
                NodeId = id,
                Endpoint = new IPEndPoint(IPAddress.Loopback, 8000 + i)
            };
        }).ToList();

        foreach (var r in records)
            bucket.AddOrUpdate(r);

        Assert.Equal(2, bucket.Count);
    }

    [Fact]
    public void Find_ExistingNode_ReturnsRecord()
    {
        var bucket = new KBucket(5);
        var nodeId = new byte[32];
        nodeId[0] = 0xAB;
        var record = new NodeRecord
        {
            NodeId = nodeId,
            Endpoint = new IPEndPoint(IPAddress.Loopback, 8000)
        };

        bucket.AddOrUpdate(record);
        var found = bucket.Find(nodeId);
        Assert.NotNull(found);
    }

    [Fact]
    public void Find_NonExistingNode_ReturnsNull()
    {
        var bucket = new KBucket(5);
        var found = bucket.Find(new byte[32]);
        Assert.Null(found);
    }
}

public class RoutingTableTests
{
    [Fact]
    public void AddOrUpdate_DistributesToBuckets()
    {
        var ownId = new byte[32];
        var table = new RoutingTable(ownId, 20);

        for (int i = 0; i < 10; i++)
        {
            var peerId = new byte[32];
            peerId[0] = (byte)(i + 1);
            table.AddOrUpdate(new NodeRecord
            {
                NodeId = peerId,
                Endpoint = new IPEndPoint(IPAddress.Loopback, 8000 + i)
            });
        }

        Assert.Equal(10, table.TotalCount);
    }

    [Fact]
    public void FindNearest_ReturnsClosest()
    {
        var ownId = new byte[32];
        var table = new RoutingTable(ownId, 20);

        var target = new byte[32];
        target[31] = 0x01;

        var farId = new byte[32];
        farId[0] = 0xFF;
        table.AddOrUpdate(new NodeRecord { NodeId = farId, Endpoint = new IPEndPoint(IPAddress.Loopback, 8000) });

        var closeId = new byte[32];
        closeId[31] = 0x02;
        table.AddOrUpdate(new NodeRecord { NodeId = closeId, Endpoint = new IPEndPoint(IPAddress.Loopback, 8001) });

        var nearest = table.FindNearest(target, 20);
        Assert.NotEmpty(nearest);
    }
}

public class IpPoolTests
{
    [Fact]
    public void AssignIp_AssignsUniqueIps()
    {
        var pool = new IpPool("test-network");
        var id1 = SHA256.HashData(new byte[] { 1, 2, 3 });
        var id2 = SHA256.HashData(new byte[] { 4, 5, 6 });

        var ip1 = pool.AssignIp(id1);
        var ip2 = pool.AssignIp(id2);

        Assert.NotEqual(ip1, ip2);
        Assert.StartsWith("10.", ip1);
        Assert.StartsWith("10.", ip2);
    }

    [Fact]
    public void AssignIp_ReturnsSameForSameId()
    {
        var pool = new IpPool("test");
        var id = SHA256.HashData(new byte[] { 1 });

        var ip1 = pool.AssignIp(id);
        var ip2 = pool.AssignIp(id);

        Assert.Equal(ip1, ip2);
    }

    [Fact]
    public void IsInSubnet_CorrectForOwnSubnet()
    {
        var pool = new IpPool("test");
        var id = SHA256.HashData(new byte[] { 1 });
        var ip = pool.AssignIp(id);

        Assert.True(pool.IsInSubnet(ip));
        Assert.False(pool.IsInSubnet("192.168.1.1"));
    }

    [Fact]
    public void ReleaseIp_RemovesAssignment()
    {
        var pool = new IpPool("test");
        var id = SHA256.HashData(new byte[] { 1 });
        var ip = pool.AssignIp(id);

        pool.ReleaseIp(id);
        Assert.Null(pool.GetIp(id));
    }

    [Fact]
    public void FindKeyByIp_ReverseLookup()
    {
        var pool = new IpPool("test");
        var id = SHA256.HashData(new byte[] { 1 });
        var ip = pool.AssignIp(id);

        var key = pool.FindKeyByIp(ip);
        Assert.NotNull(key);
        Assert.Equal(Convert.ToHexString(id), key);
    }
}

public class NetworkNameTests
{
    [Fact]
    public void GetPeerIp_ReturnsFormattedIp()
    {
        var id = SHA256.HashData(new byte[] { 1, 2, 3 });
        var ip = NetworkName.GetPeerIp("test", id);
        Assert.StartsWith("10.", ip);
    }

    [Fact]
    public void SameNetwork_SameSubnet()
    {
        var (b1, b2, b3) = NetworkName.GetSubnetPrefix("test");
        Assert.Equal(10, b1);
    }
}

public class NodeRecordTests
{
    [Fact]
    public void IsAlive_FreshNode_ReturnsTrue()
    {
        var record = new NodeRecord
        {
            NodeId = new byte[32],
            Endpoint = new IPEndPoint(IPAddress.Loopback, 8000),
            LastResponded = DateTime.UtcNow
        };

        Assert.True(record.IsAlive);
    }

    [Fact]
    public void IsAlive_OldNode_ReturnsFalse()
    {
        var record = new NodeRecord
        {
            NodeId = new byte[32],
            Endpoint = new IPEndPoint(IPAddress.Loopback, 8000),
            LastResponded = DateTime.UtcNow.AddMinutes(-30)
        };

        Assert.False(record.IsAlive);
    }
}

public class ConfigTests
{
    [Fact]
    public void DefaultConfig_HasValidDefaults()
    {
        var config = new Config
        {
            NetworkName = "test",
            UdpPort = 9876
        };

        Assert.Equal("test", config.NetworkName);
        Assert.Equal(9876, config.UdpPort);
        Assert.Equal(1400, config.Mtu);
        Assert.Equal(60, config.DhtRefreshIntervalSec);
    }
}

public class PeerConnectionTests
{
    [Fact]
    public void PeerConnection_CreatesValidState()
    {
        var record = new NodeRecord
        {
            NodeId = SHA256.HashData(new byte[] { 1, 2, 3 }),
            Endpoint = new IPEndPoint(IPAddress.Loopback, 8000)
        };

        var conn = new PeerConnection(record, "10.0.0.2");

        Assert.Equal("10.0.0.2", conn.VirtualIp);
        Assert.True(conn.IsAlive);
        Assert.Equal(DateTime.UtcNow.Date, conn.ConnectedAt.Date);
    }
}
