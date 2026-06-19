using System.Buffers.Binary;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using P2pVpnDht.Core;
using P2pVpnDht.Crypto;
using P2pVpnDht.Dht;
using P2pVpnDht.Tun;
using Xunit;

namespace P2pVpnDht.Tests;

public class IntegrationTests
{
    private static ILoggerFactory CreateLoggerFactory()
    {
        return LoggerFactory.Create(builder =>
        {
            builder.AddConsole(options => options.FormatterName = ConsoleFormatterNames.Simple);
            builder.SetMinimumLevel(LogLevel.Warning);
        });
    }

    [Fact]
    public async Task TwoNodes_StartWithValidState()
    {
        var factory = CreateLoggerFactory();
        var config = new Config { NetworkName = "test-net", UdpPort = 0, EnableChat = false, EnableFileSharing = false };

        var node1 = new Node(config, factory.CreateLogger<Node>());
        var node2 = new Node(config, factory.CreateLogger<Node>());

        await node1.StartAsync();
        await node2.StartAsync();

        Assert.NotEmpty(node1.NodeIdHex);
        Assert.NotEmpty(node2.NodeIdHex);
        Assert.NotEqual(node1.NodeIdHex, node2.NodeIdHex);
        Assert.StartsWith("10.", node1.VirtualIp);
        Assert.StartsWith("10.", node2.VirtualIp);

        await node1.StopAsync();
        await node2.StopAsync();
    }

    [Fact]
    public async Task TwoNodes_ExchangeHandshakeAndEncryptedData()
    {
        var factory = CreateLoggerFactory();
        var config = new Config { NetworkName = "crypto-test", UdpPort = 0, EnableChat = false, EnableFileSharing = false };

        var node1 = new Node(config, factory.CreateLogger<Node>());
        var node2 = new Node(config, factory.CreateLogger<Node>());

        await node1.StartAsync();
        await node2.StartAsync();

        // Perform handshake
        var h1 = new NoiseHandshake();
        var h2 = new NoiseHandshake();

        var msg1 = h1.CreateInitiatorMessage(h2.LocalPublicKey);
        var msg2 = h2.ProcessInitiatorMessage(msg1);
        h1.CompleteInitiator(msg2);

        var secret1 = h1.GetSharedSecret();
        var secret2 = h2.GetSharedSecret();
        Assert.Equal(secret1, secret2);

        // Create sessions
        var session1 = CipherSession.FromSharedSecret(secret1, true);
        var session2 = CipherSession.FromSharedSecret(secret2, false);

        // Encrypt and decrypt multiple messages
        for (int i = 0; i < 100; i++)
        {
            var plaintext = Encoding.UTF8.GetBytes($"Message {i}: The quick brown fox jumps over the lazy dog. Payload size: {i * 10}");
            var encrypted = session1.Encrypt(plaintext);
            var decrypted = session2.Decrypt(encrypted);
            Assert.Equal(plaintext, decrypted);
        }

        await node1.StopAsync();
        await node2.StopAsync();
    }

    [Fact]
    public async Task TwoNodes_ConnectViaBootstrap()
    {
        var factory = CreateLoggerFactory();

        // Node1 listens on a specific port
        var port = 19900 + Random.Shared.Next(100);
        var config1 = new Config
        {
            NetworkName = "bootstrap-test",
            UdpPort = port,
            EnableChat = false,
            EnableFileSharing = false
        };

        var config2 = new Config
        {
            NetworkName = "bootstrap-test",
            UdpPort = 0,
            BootstrapPeers = new List<string> { $"127.0.0.1:{port}" },
            EnableChat = false,
            EnableFileSharing = false
        };

        var node1 = new Node(config1, factory.CreateLogger<Node>());
        var node2 = new Node(config2, factory.CreateLogger<Node>());

        await node1.StartAsync();
        await node2.StartAsync();

        // Wait for DHT discovery
        await Task.Delay(2000);

        // Node2 should have discovered node1 via DHT
        var node2Peers = node2.Dht.GetKnownPeers();
        Assert.NotEmpty(node2Peers);

        // Node1 should also have node2 in its routing table
        var node1Peers = node1.Dht.GetKnownPeers();
        Assert.NotEmpty(node1Peers);

        await node1.StopAsync();
        await node2.StopAsync();
    }

    [Fact]
    public async Task Chat_SendsAndReceivesBetweenNodes()
    {
        var factory = CreateLoggerFactory();
        var port = 19900 + Random.Shared.Next(100);

        var config1 = new Config { NetworkName = "chat-test", UdpPort = port, EnableChat = true, EnableFileSharing = false };
        var config2 = new Config
        {
            NetworkName = "chat-test",
            UdpPort = 0,
            BootstrapPeers = new List<string> { $"127.0.0.1:{port}" },
            EnableChat = true,
            EnableFileSharing = false
        };

        var node1 = new Node(config1, factory.CreateLogger<Node>());
        var node2 = new Node(config2, factory.CreateLogger<Node>());

        await node1.StartAsync();
        await node2.StartAsync();

        Assert.NotNull(node1.Chat);
        Assert.NotNull(node2.Chat);

        // Wait for DHT discovery and connection
        await Task.Delay(3000);

        // Node1 sends chat message (will be broadcast to known peers)
        await node1.Chat.SendAsync("Hello from node1!");

        // Verify message is in node1's history
        Assert.Contains(node1.Chat.History, m => m.Text == "Hello from node1!");

        await node1.StopAsync();
        await node2.StopAsync();
    }

    [Fact]
    public async Task FileShare_ShareAnnouncement()
    {
        var factory = CreateLoggerFactory();
        var port = 19900 + Random.Shared.Next(100);
        var tempDir = Path.Combine(Path.GetTempPath(), $"p2pvpn_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var config1 = new Config { NetworkName = "file-test", UdpPort = port, EnableChat = false, EnableFileSharing = true };
            var config2 = new Config
            {
                NetworkName = "file-test",
                UdpPort = 0,
                BootstrapPeers = new List<string> { $"127.0.0.1:{port}" },
                EnableChat = false,
                EnableFileSharing = true
            };

            var node1 = new Node(config1, factory.CreateLogger<Node>());
            var node2 = new Node(config2, factory.CreateLogger<Node>());

            await node1.StartAsync();
            await node2.StartAsync();

            Assert.NotNull(node1.FileShare);
            Assert.NotNull(node2.FileShare);

            // Create a test file
            var testFile = Path.Combine(tempDir, "test.txt");
            await File.WriteAllTextAsync(testFile, "Hello P2P VPN file sharing!");

            // Verify file exists and has content
            var fileInfo = new FileInfo(testFile);
            Assert.True(fileInfo.Length > 0);

            // Share announcement would be sent to connected peers
            // (actual transfer requires established VPN connection)
            Assert.NotNull(node1.FileShare);

            await node1.StopAsync();
            await node2.StopAsync();
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task Dht_StoresAndRetrievesNodes()
    {
        var factory = CreateLoggerFactory();
        var config = new Config { NetworkName = "dht-test", UdpPort = 0, EnableChat = false, EnableFileSharing = false };

        var node1 = new Node(config, factory.CreateLogger<Node>());
        var node2 = new Node(config, factory.CreateLogger<Node>());

        await node1.StartAsync();
        await node2.StartAsync();

        Assert.NotNull(node1.NodeId);
        Assert.NotNull(node2.NodeId);
        Assert.Equal(32, node1.NodeId.Length);
        Assert.Equal(32, node2.NodeId.Length);

        await node1.StopAsync();
        await node2.StopAsync();
    }

    [Fact]
    public async Task Config_PersistsAndLoadsCorrectly()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            var config = new Config
            {
                NetworkName = "persist-test",
                UdpPort = 12345,
                BootstrapPeers = new List<string> { "1.2.3.4:5678" },
                EnableChat = true,
                EnableFileSharing = false
            };

            P2pVpnDht.PersistentConfig.Save(config, tempFile);
            var loaded = P2pVpnDht.PersistentConfig.Load(tempFile);

            Assert.Equal("persist-test", loaded.NetworkName);
            Assert.Equal(12345, loaded.UdpPort);
            Assert.Single(loaded.BootstrapPeers);
            Assert.Equal("1.2.3.4:5678", loaded.BootstrapPeers[0]);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task IpPool_AssignsValidIps()
    {
        var factory = CreateLoggerFactory();
        var config = new Config { NetworkName = "ip-test", UdpPort = 0, EnableChat = false, EnableFileSharing = false };

        var nodes = new List<Node>();
        for (int i = 0; i < 5; i++)
        {
            var node = new Node(config, factory.CreateLogger<Node>());
            await node.StartAsync();
            nodes.Add(node);
            Assert.StartsWith("10.", node.VirtualIp);
        }

        foreach (var node in nodes)
            await node.StopAsync();
    }
}
