using System;
using System.Threading.Tasks;
using Xunit;
using P2PVPN.Core.Models;
using P2PVPN.Core.Interfaces;

namespace P2PVPN.Tests
{
    public class NodeIdTests
    {
        [Fact]
        public void NodeId_Generate_CreatesUniqueIds()
        {
            var id1 = NodeId.Generate();
            var id2 = NodeId.Generate();

            Assert.NotEqual(id1, id2);
        }

        [Fact]
        public void NodeId_Constructor_ValidatesLength()
        {
            var bytes = new byte[20];
            var nodeId = new NodeId(bytes);

            Assert.Equal(20, nodeId.Length);
        }

        [Fact]
        public void NodeId_Constructor_ThrowsOnInvalidLength()
        {
            var bytes = new byte[16];
            Assert.Throws<ArgumentException>(() => new NodeId(bytes));
        }

        [Fact]
        public void NodeId_ToString_ReturnsHexString()
        {
            var bytes = new byte[20];
            var nodeId = new NodeId(bytes);
            var hex = nodeId.ToString();

            Assert.NotEmpty(hex);
            Assert.Equal(40, hex.Length); // 20 bytes = 40 hex chars
        }

        [Fact]
        public void NodeId_Distance_CalculatesCorrectly()
        {
            var bytes1 = new byte[20];
            var bytes2 = new byte[20];
            bytes2[0] = 0xFF;

            var nodeId1 = new NodeId(bytes1);
            var nodeId2 = new NodeId(bytes2);

            var distance = nodeId1.Distance(nodeId2);
            Assert.Greater(distance, 0);
        }

        [Fact]
        public void NodeId_Equality_WorksCorrectly()
        {
            var bytes = new byte[20];
            var nodeId1 = new NodeId(bytes);
            var nodeId2 = new NodeId(bytes);

            Assert.Equal(nodeId1, nodeId2);
        }
    }

    public class PeerNodeTests
    {
        [Fact]
        public void PeerNode_Constructor_StoresValues()
        {
            var nodeId = NodeId.Generate();
            var ipAddress = System.Net.IPAddress.Parse("192.168.1.100");
            int port = 8000;

            var peer = new PeerNode(nodeId, ipAddress, port);

            Assert.Equal(nodeId, peer.NodeId);
            Assert.Equal(ipAddress, peer.IpAddress);
            Assert.Equal(port, peer.Port);
            Assert.False(peer.IsConnected);
        }

        [Fact]
        public void PeerNode_ToString_FormatsCorrectly()
        {
            var nodeId = NodeId.Generate();
            var ipAddress = System.Net.IPAddress.Parse("192.168.1.100");
            var peer = new PeerNode(nodeId, ipAddress, 8000);

            var str = peer.ToString();
            Assert.Contains("192.168.1.100", str);
            Assert.Contains("8000", str);
        }
    }

    public class LoggerTests
    {
        [Fact]
        public void ConsoleLogger_LogsMessages()
        {
            var logger = new ConsoleLogger("Test");

            // These should not throw
            logger.Debug("Debug message");
            logger.Info("Info message");
            logger.Warning("Warning message");
            logger.Error("Error message");
            logger.Error("Error with exception", new Exception("Test exception"));
        }
    }

    public class CryptoTests
    {
        [Fact]
        public void CryptoProvider_GenerateKeyPair_CreatesValidKeys()
        {
            var crypto = new Encryption.Implementation.CryptoProvider();
            var (publicKey, privateKey) = crypto.GenerateKeyPair();

            Assert.NotEmpty(publicKey);
            Assert.NotEmpty(privateKey);
            Assert.NotEqual(publicKey, privateKey);
        }

        [Fact]
        public void CryptoProvider_EncryptDecrypt_RoundTrip()
        {
            var crypto = new Encryption.Implementation.CryptoProvider();
            var (publicKey, privateKey) = crypto.GenerateKeyPair();

            var originalData = System.Text.Encoding.UTF8.GetBytes("Hello, P2P VPN!");
            var encrypted = crypto.Encrypt(originalData, publicKey);
            var decrypted = crypto.Decrypt(encrypted, privateKey);

            Assert.Equal(originalData, decrypted);
        }

        [Fact]
        public void CryptoProvider_SymmetricEncryptDecrypt_RoundTrip()
        {
            var crypto = new Encryption.Implementation.CryptoProvider();
            var key = new byte[32];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
            {
                rng.GetBytes(key);
            }

            var originalData = System.Text.Encoding.UTF8.GetBytes("Symmetric encryption test");
            var (ciphertext, iv, tag) = crypto.EncryptSymmetric(originalData, key);
            var decrypted = crypto.DecryptSymmetric(ciphertext, key, iv, tag);

            Assert.Equal(originalData, decrypted);
        }

        [Fact]
        public void CryptoProvider_SignVerify_WorksCorrectly()
        {
            var crypto = new Encryption.Implementation.CryptoProvider();
            var (publicKey, privateKey) = crypto.GenerateKeyPair();

            var data = System.Text.Encoding.UTF8.GetBytes("Sign this message");
            var signature = crypto.Sign(data, privateKey);
            var isValid = crypto.VerifySignature(data, signature, publicKey);

            Assert.True(isValid);
        }
    }

    public class PeerExchangeTests
    {
        [Fact]
        public void PeerExchangeProtocol_SerializeDeserialize_RoundTrip()
        {
            var peers = new System.Collections.Generic.List<PeerNode>();
            for (int i = 0; i < 5; i++)
            {
                var peer = new PeerNode(
                    NodeId.Generate(),
                    System.Net.IPAddress.Parse($"192.168.1.{100 + i}"),
                    8000 + i
                );
                peers.Add(peer);
            }

            var serialized = P2PVPN.DHT.PeerExchange.PeerExchangeProtocol.SerializePeers(peers);
            var deserialized = P2PVPN.DHT.PeerExchange.PeerExchangeProtocol.DeserializePeers(serialized);

            Assert.Equal(peers.Count, deserialized.Count());
        }
    }
}
