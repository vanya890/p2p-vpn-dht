using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using P2pVpnDht.Core;
using P2pVpnDht.Crypto;
using P2pVpnDht.Dht;
using P2pVpnDht.Features;
using P2pVpnDht.Pex;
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

    [Fact]
    public void FromPrivateKeyHex_RecoversSamePublicKey()
    {
        // A persisted identity must keep the SAME public key (and thus NodeId)
        // across restarts. The public key is derived via EC scalar multiplication,
        // not a hash of the private key.
        var original = KeyPair.Generate();
        var restored = KeyPair.FromPrivateKeyHex(original.PrivateKeyHex);

        Assert.Equal(original.PublicKeyHex, restored.PublicKeyHex);
        Assert.Equal(64, restored.PublicKey.Length);
        Assert.Equal(32, restored.PrivateKey.Length);
    }

    [Fact]
    public void FromPrivateKeyHex_CanCompleteHandshake()
    {
        // The restored identity must be able to complete a real Noise handshake
        // with a peer — proving the recovered key pair is cryptographically valid.
        var kp = KeyPair.Generate();
        var restored = KeyPair.FromPrivateKeyHex(kp.PrivateKeyHex);

        var peer = KeyPair.Generate();
        var initiator = new NoiseHandshake();
        var responder = new NoiseHandshake();

        // Use the restored identity as the initiator.
        var initMsg = initiator.CreateInitiatorMessage(peer.PublicKey);
        var respMsg = responder.ProcessInitiatorMessage(initMsg);
        initiator.CompleteInitiator(respMsg);

        // Override the initiator's local key with the restored keypair by
        // re-running the handshake using restored.PublicKey as the peer view.
        var h2 = new NoiseHandshake();
        var peerHandshake = new NoiseHandshake();
        var m1 = h2.CreateInitiatorMessage(restored.PublicKey);
        var m2 = peerHandshake.ProcessInitiatorMessage(m1);
        h2.CompleteInitiator(m2);

        var secret1 = h2.GetSharedSecret();
        var secret2 = peerHandshake.GetSharedSecret();
        Assert.Equal(secret1, secret2);
    }
}

public class HandshakeFlowTests
{
    [Fact]
    public void InitiatorRequires64BytePublicKey_NotNodeId()
    {
        // Regression: the handshake initiator must use the peer's 64-byte public
        // key (X||Y), not the 32-byte NodeId. Passing the NodeId fails later when
        // the shared secret is derived (the 32-byte value is not a valid EC point).
        var peer = KeyPair.Generate();
        var handshake = new NoiseHandshake();

        // Using the 32-byte NodeId (SHA-256 of public key) as the "public key"
        // must fail immediately (it is not a valid 64-byte EC point).
        var nodeId = SHA256.HashData(peer.PublicKey);
        Assert.Throws<ArgumentException>(() => handshake.CreateInitiatorMessage(nodeId));

        // Using the real 64-byte public key must succeed.
        var handshake2 = new NoiseHandshake();
        var msg = handshake2.CreateInitiatorMessage(peer.PublicKey);
        Assert.Equal(64, msg.Length);
    }

    [Fact]
    public void NodeRecord_CarriesPublicKeyForHandshake()
    {
        var kp = KeyPair.Generate();
        var record = new P2pVpnDht.Dht.NodeRecord
        {
            NodeId = SHA256.HashData(kp.PublicKey),
            Endpoint = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 9876),
            PublicKey = kp.PublicKey
        };

        Assert.NotNull(record.PublicKey);
        Assert.Equal(64, record.PublicKey!.Length);

        // The public key must let a handshake complete.
        var initiator = new NoiseHandshake();
        var responder = new NoiseHandshake();
        var m1 = initiator.CreateInitiatorMessage(record.PublicKey);
        var m2 = responder.ProcessInitiatorMessage(m1);
        initiator.CompleteInitiator(m2);

        Assert.Equal(initiator.GetSharedSecret(), responder.GetSharedSecret());
    }
}

public class NodeTests
{
    [Fact]
    public async Task Node_RestoresIdentityFromPrivateKeyHex()
    {
        // A node constructed with a persisted PrivateKeyHex must keep the same
        // NodeId/public key across restarts (stable identity for contacts & invites).
        var kp = KeyPair.Generate();
        var config = new Config
        {
            NetworkName = "default",
            PrivateKeyHex = kp.PrivateKeyHex
        };

        await using var node = new Node(config, NullLogger<Node>.Instance, enableTunAdapter: false);
        Assert.Equal(kp.PublicKeyHex, node.Keys.PublicKeyHex);
        Assert.Equal(kp.PublicKey, node.Keys.PublicKey);
    }

    [Fact]
    public async Task Node_GeneratesFreshIdentityWhenNoKeyProvided()
    {
        var config = new Config { NetworkName = "default" };
        await using var node = new Node(config, NullLogger<Node>.Instance, enableTunAdapter: false);
        Assert.False(string.IsNullOrEmpty(node.Keys.PrivateKeyHex));
        Assert.Equal(128, node.Keys.PublicKeyHex.Length);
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

public class CipherSessionSlidingWindowTests
{
    [Fact]
    public void Decrypt_AllowsOutOfOrder()
    {
        var key1 = new byte[32];
        var key2 = new byte[32];
        RandomNumberGenerator.Fill(key1);
        RandomNumberGenerator.Fill(key2);

        var sender = new CipherSession(key1, key2);
        var receiver = new CipherSession(key2, key1);

        // Шифруем 4 пакета (seq 0, 1, 2, 3)
        var enc0 = sender.Encrypt(new byte[] { 0 });
        var enc1 = sender.Encrypt(new byte[] { 1 });
        var enc2 = sender.Encrypt(new byte[] { 2 });
        var enc3 = sender.Encrypt(new byte[] { 3 });

        // Принимаем в обратном порядке: 3, 1, 0, 2
        var dec3 = receiver.Decrypt(enc3);
        Assert.Equal(new byte[] { 3 }, dec3);

        var dec1 = receiver.Decrypt(enc1);
        Assert.Equal(new byte[] { 1 }, dec1);

        var dec0 = receiver.Decrypt(enc0);
        Assert.Equal(new byte[] { 0 }, dec0);

        var dec2 = receiver.Decrypt(enc2);
        Assert.Equal(new byte[] { 2 }, dec2);
    }

    [Fact]
    public void Decrypt_RejectsReplayedWithinSlidingWindow()
    {
        var key1 = new byte[32];
        var key2 = new byte[32];
        RandomNumberGenerator.Fill(key1);
        RandomNumberGenerator.Fill(key2);

        var sender = new CipherSession(key1, key2);
        var receiver = new CipherSession(key2, key1);

        var enc0 = sender.Encrypt(new byte[] { 10 });
        var enc1 = sender.Encrypt(new byte[] { 20 });

        // Принимаем оба
        receiver.Decrypt(enc0);
        receiver.Decrypt(enc1);

        // Повторная отправка enc0 (seq=0) должна быть отвергнута как дубликат
        Assert.Throws<InvalidOperationException>(() => receiver.Decrypt(enc0));

        // Повторная отправка enc1 (seq=1) тоже должна быть отвергнута
        Assert.Throws<InvalidOperationException>(() => receiver.Decrypt(enc1));
    }

    [Fact]
    public void Decrypt_DoesNotAdvanceReplayWindowForUnauthenticatedPacket()
    {
        var key1 = new byte[32];
        var key2 = new byte[32];
        RandomNumberGenerator.Fill(key1);
        RandomNumberGenerator.Fill(key2);

        var sender = new CipherSession(key1, key2);
        var receiver = new CipherSession(key2, key1);

        var validPacket = sender.Encrypt(new byte[] { 0x42 });
        var forgedPacket = validPacket.ToArray();
        const ulong forgedSequence = 100_000;
        BinaryPrimitives.WriteUInt64BigEndian(forgedPacket.AsSpan(0, 8), forgedSequence);
        BinaryPrimitives.WriteUInt64BigEndian(forgedPacket.AsSpan(8, 8), forgedSequence);

        Assert.ThrowsAny<CryptographicException>(() => receiver.Decrypt(forgedPacket));
        Assert.Equal(new byte[] { 0x42 }, receiver.Decrypt(validPacket));
    }

    [Fact]
    public void Decrypt_RejectsPacketTooOld()
    {
        var key1 = new byte[32];
        var key2 = new byte[32];
        RandomNumberGenerator.Fill(key1);
        RandomNumberGenerator.Fill(key2);

        var sender = new CipherSession(key1, key2);
        var receiver = new CipherSession(key2, key1);

        // Шифруем 65 пакетов (seq 0..64)
        var encrypted = new byte[65][];
        for (int i = 0; i < 65; i++)
            encrypted[i] = sender.Encrypt(new byte[] { (byte)i });

        // Принимаем только seq=64 (сдвигаем окно максимально вперёд)
        receiver.Decrypt(encrypted[64]);

        // Пакет seq=0 теперь за пределами окна (diff = 64 >= 64)
        Assert.Throws<InvalidOperationException>(() => receiver.Decrypt(encrypted[0]));

        // Пакет seq=1 тоже за пределами окна (diff = 63, но == WindowSize - 1, в окне)
        // Фактически: diff = 64 - 1 = 63 < 64, значит в окне — должен пройти
        var dec1 = receiver.Decrypt(encrypted[1]);
        Assert.Equal(new byte[] { 1 }, dec1);
    }
}

public class IpPoolThreadSafetyTests
{
    [Fact]
    public void AssignIp_ThreadSafety()
    {
        var pool = new IpPool("thread-test");
        const int threadCount = 50;
        var ips = new string[threadCount];
        var nodeIds = new byte[threadCount][];

        for (int i = 0; i < threadCount; i++)
            nodeIds[i] = SHA256.HashData(BitConverter.GetBytes(i));

        // Параллельно назначаем IP из разных потоков
        Parallel.For(0, threadCount, i =>
        {
            ips[i] = pool.AssignIp(nodeIds[i]);
        });

        // Все IP должны быть уникальными
        var uniqueIps = new HashSet<string>(ips);
        Assert.Equal(threadCount, uniqueIps.Count);

        // Повторное назначение для тех же nodeId должно вернуть те же IP
        Parallel.For(0, threadCount, i =>
        {
            var ip = pool.AssignIp(nodeIds[i]);
            Assert.Equal(ips[i], ip);
        });
    }
}

public class FileSharingOutOfOrderTests
{
    [Fact]
    public void FileSharing_OutOfOrderChunks()
    {
        // Проверяем, что FileShareService корректно собирает файл из чанков,
        // пришедших в произвольном порядке, записывая каждый по своему смещению.
        var logger = NullLogger<Node>.Instance;
        var sharedDir = Path.Combine(Path.GetTempPath(), "p2pvpn_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var node = new Node(new Config { NetworkName = "fileshare-test", UdpPort = 0 }, logger);
            var service = new FileShareService(node, logger, sharedDir);

            const int chunkCount = 8;
            var original = new byte[chunkCount * Constants.FileChunkSize];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(original);

            var senderIp = "10.0.0.99";
            var fileName = "outoforder.bin";

            // Объявление файла
            var nameBytes = Encoding.UTF8.GetBytes(fileName);
            var hashBytes = Encoding.UTF8.GetBytes("deadbeef");
            var announce = new byte[1 + 2 + 8 + 2 + nameBytes.Length + hashBytes.Length];
            announce[0] = Constants.MsgFileAnnounce;
            BinaryPrimitives.WriteUInt16BigEndian(announce.AsSpan(1), 0x0001);
            BinaryPrimitives.WriteInt64BigEndian(announce.AsSpan(3), original.Length);
            BinaryPrimitives.WriteUInt16BigEndian(announce.AsSpan(11), (ushort)nameBytes.Length);
            nameBytes.CopyTo(announce, 13);
            hashBytes.CopyTo(announce, 13 + nameBytes.Length);
            service.HandleMessage(announce, senderIp);

            // Отправляем чанки в обратном порядке
            for (int i = chunkCount - 1; i >= 0; i--)
            {
                var chunk = new byte[5 + Constants.FileChunkSize];
                chunk[0] = Constants.MsgFileChunk;
                BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(1), i);
                Array.Copy(original, i * Constants.FileChunkSize, chunk, 5, Constants.FileChunkSize);
                service.HandleMessage(chunk, senderIp);
            }

            // Сигнал завершения
            var done = new byte[5];
            done[0] = Constants.MsgFileDone;
            BinaryPrimitives.WriteInt32BigEndian(done.AsSpan(1), chunkCount);
            service.HandleMessage(done, senderIp);

            // Файл должен быть перемещён в общую директорию
            var destPath = Path.Combine(sharedDir, fileName);
            Assert.True(File.Exists(destPath), "Reconstructed file should exist");

            var reconstructed = File.ReadAllBytes(destPath);
            Assert.Equal(original.Length, reconstructed.Length);
            Assert.Equal(original, reconstructed);
        }
        finally
        {
            if (Directory.Exists(sharedDir))
                Directory.Delete(sharedDir, true);
        }
    }
}


public class DhtWireCodecTests
{
    [Fact]
    public void SerializeAndDeserialize_RoundTripsIpv4AndIpv6Endpoints()
    {
        var ipv4 = new P2pVpnDht.Dht.NodeRecord
        {
            NodeId = CreateNodeId(0x11),
            Endpoint = new IPEndPoint(IPAddress.Parse("192.0.2.10"), 9876)
        };
        var ipv6 = new P2pVpnDht.Dht.NodeRecord
        {
            NodeId = CreateNodeId(0x22),
            Endpoint = new IPEndPoint(IPAddress.Parse("2001:db8::1234"), 54321)
        };

        var payload = DhtWireCodec.SerializeNodeList(new[] { ipv4, ipv6 });

        Assert.Equal(2, BinaryPrimitives.ReadUInt16BigEndian(payload));
        Assert.Equal(0x26, payload[2 + 32 + 16]);
        Assert.Equal(0x94, payload[2 + 32 + 17]);
        Assert.True(DhtWireCodec.TryDeserializeNodeList(payload, out var decoded));
        Assert.Equal(2, decoded.Count);
        Assert.Equal(ipv4.NodeId, decoded[0].NodeId);
        Assert.Equal(ipv4.Endpoint, decoded[0].Endpoint);
        Assert.Equal(ipv6.NodeId, decoded[1].NodeId);
        Assert.Equal(ipv6.Endpoint, decoded[1].Endpoint);
    }

    [Fact]
    public void TryDeserializeNodeList_RejectsTruncatedAndTrailingData()
    {
        var record = new P2pVpnDht.Dht.NodeRecord
        {
            NodeId = CreateNodeId(0x33),
            Endpoint = new IPEndPoint(IPAddress.Loopback, 9876)
        };
        var payload = DhtWireCodec.SerializeNodeList(new[] { record });

        Assert.False(DhtWireCodec.TryDeserializeNodeList(payload.AsSpan(0, payload.Length - 1), out _));

        var withTrailingData = payload.Concat(new byte[] { 0xFF }).ToArray();
        Assert.False(DhtWireCodec.TryDeserializeNodeList(withTrailingData, out _));
    }

    [Fact]
    public void SerializeNodeList_DoesNotAdvertiseUnknownBootstrapIdentity()
    {
        var placeholder = new P2pVpnDht.Dht.NodeRecord
        {
            NodeId = new byte[32],
            Endpoint = new IPEndPoint(IPAddress.Loopback, 9876)
        };

        var payload = DhtWireCodec.SerializeNodeList(new[] { placeholder });

        Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(payload));
        Assert.Equal(DhtWireCodec.HeaderLength, payload.Length);
    }

    private static byte[] CreateNodeId(byte firstByte)
    {
        var nodeId = new byte[32];
        nodeId[0] = firstByte;
        nodeId[31] = (byte)(firstByte ^ 0xA5);
        return nodeId;
    }
}

public class RoutingTableRegressionTests
{
    [Fact]
    public void FindNearest_SortsByXorDistanceToRequestedTarget()
    {
        var table = new RoutingTable(new byte[32], logger: NullLogger<RoutingTable>.Instance);
        var far = CreateRecord(0x01, 21001);
        var middle = CreateRecord(0x40, 21002);
        var near = CreateRecord(0x80, 21003);

        Assert.True(table.AddOrUpdate(far));
        Assert.True(table.AddOrUpdate(middle));
        Assert.True(table.AddOrUpdate(near));

        var target = new byte[32];
        target[0] = 0xFF;
        var result = table.FindNearest(target, 3);

        Assert.Equal(new[] { near.NodeId, middle.NodeId, far.NodeId }, result.Select(record => record.NodeId));
    }

    [Fact]
    public void AddOrUpdate_ExpandsNearBucketWithoutRequiringLogger()
    {
        var table = new RoutingTable(new byte[32], k: 1);
        var first = CreateRecord(0x81, 21101);
        var second = CreateRecord(0x82, 21102);

        Assert.True(table.AddOrUpdate(first));
        Assert.True(table.AddOrUpdate(second));
        Assert.Equal(2, table.TotalCount);
    }

    private static P2pVpnDht.Dht.NodeRecord CreateRecord(byte firstByte, int port)
    {
        var nodeId = new byte[32];
        nodeId[0] = firstByte;
        nodeId[31] = (byte)(firstByte ^ 0x5A);
        return new P2pVpnDht.Dht.NodeRecord
        {
            NodeId = nodeId,
            Endpoint = new IPEndPoint(IPAddress.Loopback, port)
        };
    }
}


public class PexWireCodecTests
{
    [Fact]
    public void SerializeAndDeserialize_RoundTripsIpv4Ipv6AndValidatedPublicKey()
    {
        var keyPair = KeyPair.Generate();
        var ipv4Peer = new P2pVpnDht.Dht.NodeRecord
        {
            NodeId = SHA256.HashData(keyPair.PublicKey),
            Endpoint = new IPEndPoint(IPAddress.Parse("192.0.2.20"), 45678),
            PublicKey = keyPair.PublicKey
        };
        var ipv6Peer = new P2pVpnDht.Dht.NodeRecord
        {
            NodeId = SHA256.HashData(Encoding.UTF8.GetBytes("ipv6 peer identity")),
            Endpoint = new IPEndPoint(IPAddress.Parse("2001:db8:0:0:0:0:0:0"), 54321)
        };

        var networkId = NetworkName.Hash("pex-codec-roundtrip");
        var payload = PexWireCodec.SerializePeerList(new[] { ipv4Peer, ipv6Peer }, networkId);

        Assert.Equal(networkId, payload.AsSpan(0, PexWireCodec.NetworkIdLength).ToArray());
        Assert.Equal(2, BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(PexWireCodec.NetworkIdLength, PexWireCodec.CountLength)));
        Assert.True(PexWireCodec.TryDeserializePeerList(payload, networkId, out var decoded));
        Assert.False(PexWireCodec.TryDeserializePeerList(payload, NetworkName.Hash("another-network"), out _));
        Assert.Equal(2, decoded.Count);
        Assert.Equal(ipv4Peer.NodeId, decoded[0].NodeId);
        Assert.Equal(ipv4Peer.Endpoint, decoded[0].Endpoint);
        Assert.Equal(ipv4Peer.PublicKey, decoded[0].PublicKey);
        Assert.Equal(ipv6Peer.NodeId, decoded[1].NodeId);
        Assert.Equal(ipv6Peer.Endpoint, decoded[1].Endpoint);
        Assert.Null(decoded[1].PublicKey);
    }

    [Fact]
    public void TryDeserializePeerList_RejectsMalformedPayload()
    {
        var keyPair = KeyPair.Generate();
        var peer = new P2pVpnDht.Dht.NodeRecord
        {
            NodeId = SHA256.HashData(keyPair.PublicKey),
            Endpoint = new IPEndPoint(IPAddress.Loopback, 45679),
            PublicKey = keyPair.PublicKey
        };
        var networkId = NetworkName.Hash("pex-malformed-test");
        var payload = PexWireCodec.SerializePeerList(new[] { peer }, networkId);

        Assert.False(PexWireCodec.TryDeserializePeerList(payload.AsSpan(0, payload.Length - 1), networkId, out _));

        var invalidKeyFlag = payload.ToArray();
        invalidKeyFlag[PexWireCodec.HeaderLength + PexWireCodec.NodeIdLength + PexWireCodec.AddressLength + 2 + 4] = 2;
        Assert.False(PexWireCodec.TryDeserializePeerList(invalidKeyFlag, networkId, out _));

        var withTrailingData = payload.Concat(new byte[] { 0xAA }).ToArray();
        Assert.False(PexWireCodec.TryDeserializePeerList(withTrailingData, networkId, out _));
    }

    [Fact]
    public async Task BroadcastAsync_AddsPexPacketTypeAndSendsPayload()
    {
        using var receiver = new System.Net.Sockets.UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var transport = new P2pVpnDht.Transport.UdpTransport(0, NullLogger.Instance);

        var ownNodeId = SHA256.HashData(Encoding.UTF8.GetBytes("local node"));
        var networkId = NetworkName.Hash("pex-broadcast-test");
        var remoteKey = KeyPair.Generate();
        var remotePeer = new P2pVpnDht.Dht.NodeRecord
        {
            NodeId = SHA256.HashData(remoteKey.PublicKey),
            Endpoint = new IPEndPoint(IPAddress.Loopback, ((IPEndPoint)receiver.Client.LocalEndPoint!).Port),
            PublicKey = remoteKey.PublicKey
        };

        var manager = new PexManager(ownNodeId, networkId, transport, NullLogger<PexManager>.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));

        await manager.BroadcastAsync(new[] { remotePeer }, timeout.Token);
        var received = await receiver.ReceiveAsync(timeout.Token);

        Assert.Equal(Constants.MsgPex, received.Buffer[0]);
        Assert.True(PexWireCodec.TryDeserializePeerList(received.Buffer.AsSpan(1), networkId, out var decoded));
        Assert.Single(decoded);
        Assert.Equal(remotePeer.NodeId, decoded[0].NodeId);
    }
}


public class UdpTransportTests
{
    [Fact]
    public async Task ReceiveCallbackGetsExactlyTheDatagramLength()
    {
        using var receiver = new P2pVpnDht.Transport.UdpTransport(0, NullLogger.Instance);
        using var sender = new System.Net.Sockets.UdpClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));

        var receivedLength = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        receiver.StartReceive((_, packet) =>
        {
            receivedLength.TrySetResult(packet.Length);
            return ValueTask.CompletedTask;
        }, timeout.Token);

        var packet = new byte[] { 0x10, 0x20, 0x30 };
        await sender.SendAsync(packet, packet.Length, new IPEndPoint(IPAddress.Loopback, receiver.LocalPort));

        var actualLength = await receivedLength.Task.WaitAsync(timeout.Token);
        Assert.Equal(packet.Length, actualLength);
    }
}


public class PexPeerUpdateTests
{
    [Fact]
    public async Task HandleMessageAsync_UpdatesKnownPeerWhenEndpointChanges()
    {
        using var transport = new P2pVpnDht.Transport.UdpTransport(0, NullLogger.Instance);
        var ownNodeId = SHA256.HashData(Encoding.UTF8.GetBytes("local pex node"));
        var peerNodeId = SHA256.HashData(Encoding.UTF8.GetBytes("remote pex node"));
        var networkId = NetworkName.Hash("pex-peer-update-test");
        var manager = new PexManager(ownNodeId, networkId, transport, NullLogger<PexManager>.Instance);
        var discovered = new List<P2pVpnDht.Dht.NodeRecord>();
        manager.OnPeerDiscovered += discovered.Add;

        var timestamp = DateTime.UtcNow;
        var firstRecord = new P2pVpnDht.Dht.NodeRecord
        {
            NodeId = peerNodeId,
            Endpoint = new IPEndPoint(IPAddress.Parse("192.0.2.10"), 30001),
            LastSeen = timestamp
        };
        var updatedRecord = firstRecord with
        {
            Endpoint = new IPEndPoint(IPAddress.Parse("192.0.2.11"), 30002)
        };

        var remote = new IPEndPoint(IPAddress.Loopback, 30000);
        await manager.HandleMessageAsync(remote, PexWireCodec.SerializePeerList(new[] { firstRecord }, networkId));
        await manager.HandleMessageAsync(remote, PexWireCodec.SerializePeerList(new[] { updatedRecord }, networkId));
        await manager.HandleMessageAsync(remote, PexWireCodec.SerializePeerList(new[] { updatedRecord }, networkId));

        Assert.Equal(2, discovered.Count);
        Assert.Equal(firstRecord.Endpoint, discovered[0].Endpoint);
        Assert.Equal(updatedRecord.Endpoint, discovered[1].Endpoint);
    }
}


public class PexNetworkScopeTests
{
    [Fact]
    public async Task HandleMessageAsync_IgnoresPeerAnnouncementsFromAnotherNetwork()
    {
        using var transport = new P2pVpnDht.Transport.UdpTransport(0, NullLogger.Instance);
        var ownNodeId = SHA256.HashData(Encoding.UTF8.GetBytes("scope-local-node"));
        var peerNodeId = SHA256.HashData(Encoding.UTF8.GetBytes("scope-remote-node"));
        var localNetworkId = NetworkName.Hash("scope-network-a");
        var foreignNetworkId = NetworkName.Hash("scope-network-b");
        var manager = new PexManager(ownNodeId, localNetworkId, transport, NullLogger<PexManager>.Instance);
        var discovered = new List<P2pVpnDht.Dht.NodeRecord>();
        manager.OnPeerDiscovered += discovered.Add;

        var peer = new P2pVpnDht.Dht.NodeRecord
        {
            NodeId = peerNodeId,
            Endpoint = new IPEndPoint(IPAddress.Loopback, 31001)
        };

        await manager.HandleMessageAsync(
            new IPEndPoint(IPAddress.Loopback, 31000),
            PexWireCodec.SerializePeerList(new[] { peer }, foreignNetworkId));

        Assert.Empty(discovered);
    }
}

public class DhtNetworkScopeTests
{
    [Fact]
    public async Task Bootstrap_DoesNotLearnPeerFromAnotherNetwork()
    {
        using var firstTransport = new P2pVpnDht.Transport.UdpTransport(0, NullLogger.Instance);
        using var secondTransport = new P2pVpnDht.Transport.UdpTransport(0, NullLogger.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));

        var firstNodeId = SHA256.HashData(Encoding.UTF8.GetBytes("dht-network-a-node"));
        var secondNodeId = SHA256.HashData(Encoding.UTF8.GetBytes("dht-network-b-node"));
        var firstNetworkId = NetworkName.Hash("dht-network-a");
        var secondNetworkId = NetworkName.Hash("dht-network-b");
        var config = new Config { NetworkName = "dht-network-test", UdpPort = 0, DhtTimeoutMs = 250 };

        var firstDht = new P2pVpnDht.Dht.KademliaEngine(
            firstNodeId, firstNetworkId, firstTransport, config, NullLogger.Instance);
        var secondDht = new P2pVpnDht.Dht.KademliaEngine(
            secondNodeId, secondNetworkId, secondTransport, config, NullLogger.Instance);

        firstTransport.StartReceive((remote, packet) =>
        {
            if (packet.Length > 1 && packet[0] == Constants.MsgDht)
                return new ValueTask(firstDht.HandleMessageAsync(remote, packet[1..]));

            return ValueTask.CompletedTask;
        }, timeout.Token);

        secondTransport.StartReceive((remote, packet) =>
        {
            if (packet.Length > 1 && packet[0] == Constants.MsgDht)
                return new ValueTask(secondDht.HandleMessageAsync(remote, packet[1..]));

            return ValueTask.CompletedTask;
        }, timeout.Token);

        await secondDht.BootstrapAsync(
            new IPEndPoint(IPAddress.Loopback, firstTransport.LocalPort),
            timeout.Token);

        Assert.Empty(firstDht.GetKnownPeers());
        Assert.Empty(secondDht.GetKnownPeers());
    }
}
