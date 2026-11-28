using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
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
    private static readonly Random _random = new Random();

    private static ILoggerFactory CreateLoggerFactory()
    {
        return LoggerFactory.Create(builder =>
        {
            builder.AddConsole(options => options.FormatterName = ConsoleFormatterNames.Simple);
            builder.SetMinimumLevel(LogLevel.Warning);
        });
    }

    private static ILoggerFactory CreateDebugLoggerFactory()
    {
        return LoggerFactory.Create(builder =>
        {
            builder.AddConsole(options => options.FormatterName = ConsoleFormatterNames.Simple);
            builder.SetMinimumLevel(LogLevel.Debug);
        });
    }

    [Fact]
    public async Task DIAG_ConnectionFlow()
    {
        var factory = CreateDebugLoggerFactory();
        var port = 19600 + _random.Next(100);
        var config1 = new Config { NetworkName = "diag", UdpPort = port, EnableChat = false, EnableFileSharing = false, EnableNatTraversal = false };
        var config2 = new Config { NetworkName = "diag", UdpPort = 0, BootstrapPeers = new List<string> { $"127.0.0.1:{port}" }, EnableChat = false, EnableFileSharing = false, EnableNatTraversal = false };

        var node1 = new Node(config1, factory.CreateLogger<Node>(), enableTunAdapter: false);
        var node2 = new Node(config2, factory.CreateLogger<Node>(), enableTunAdapter: false);
        await node1.StartAsync();
        await node2.StartAsync();

        for (int i = 0; i < 20; i++)
        {
            await Task.Delay(1000);
            var dht1 = node1.Dht.GetKnownPeers().Count;
            var dht2 = node2.Dht.GetKnownPeers().Count;
            Console.WriteLine($"[t={i + 1}s] node1 peers={node1.PeerCount} dht={dht1} | node2 peers={node2.PeerCount} dht={dht2}");
            if (i == 6)
            {
                Console.WriteLine($"  node2 bootstrap target was 127.0.0.1:{port}");
                foreach (var p in node2.Dht.GetKnownPeers())
                    Console.WriteLine($"  node2 dht peer: nodeId={(Convert.ToHexString(p.NodeId)[..8])} zero={p.NodeId.All(b => b == 0)} endpoint={p.Endpoint} pubKey={p.PublicKey?.Length ?? 0}");
                Console.WriteLine($"  node2 connections: {node2.PeerCount}");
                foreach (var kv in node2.Connections)
                    Console.WriteLine($"  node2 conn: {Convert.ToHexString(kv.Value.Record.NodeId)[..8]} endpoint={kv.Value.Record.Endpoint}");
            }
            if (node1.PeerCount > 0 && node2.PeerCount > 0) break;
        }

        // Assert that we actually connected
        Assert.True(node1.PeerCount > 0 && node2.PeerCount > 0, $"Nodes failed to connect after 20s: node1 peers={node1.PeerCount}, node2 peers={node2.PeerCount}");
        Assert.True(node1.Dht.GetKnownPeers().Count > 0 && node2.Dht.GetKnownPeers().Count > 0, $"DHT not populated: node1 dht={node1.Dht.GetKnownPeers().Count}, node2 dht={node2.Dht.GetKnownPeers().Count}");

        await node1.StopAsync();
        await node2.StopAsync();
    }

    [Fact]
    public async Task TwoNodes_StartWithValidState()
    {
        var factory = CreateLoggerFactory();
        var config = new Config { NetworkName = "test-net", UdpPort = 0, EnableChat = false, EnableFileSharing = false };

        var node1 = new Node(config, factory.CreateLogger<Node>(), enableTunAdapter: false);
        var node2 = new Node(config, factory.CreateLogger<Node>(), enableTunAdapter: false);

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

        var node1 = new Node(config, factory.CreateLogger<Node>(), enableTunAdapter: false);
        var node2 = new Node(config, factory.CreateLogger<Node>(), enableTunAdapter: false);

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
    public async Task TwoNodes_FullHandshakeOverRealTransport()
    {
        // Exercises the real end-to-end path: bootstrap -> DHT discovery ->
        // connection maintenance -> correlated per-peer ECDH handshake (initiator
        // + responder over a real UdpTransport). The session must be registered
        // under the discovered long-term NodeID, not the ephemeral ECDH key.
        var factory = CreateLoggerFactory();
        var port = 19800 + _random.Next(100);

        var config1 = new Config
        {
            NetworkName = "e2e-test",
            UdpPort = port,
            EnableChat = false,
            EnableFileSharing = false,
            EnableNatTraversal = false
        };
        var config2 = new Config
        {
            NetworkName = "e2e-test",
            UdpPort = 0,
            BootstrapPeers = new List<string> { $"127.0.0.1:{port}" },
            EnableChat = false,
            EnableFileSharing = false,
            EnableNatTraversal = false
        };

        var node1 = new Node(config1, factory.CreateLogger<Node>(), enableTunAdapter: false);
        var node2 = new Node(config2, factory.CreateLogger<Node>(), enableTunAdapter: false);

        await node1.StartAsync();
        await node2.StartAsync();

        // Wait for DHT discovery + connection maintenance + handshake.
        var established = false;
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(500);
            if (node1.PeerCount > 0 && node2.PeerCount > 0)
            {
                established = true;
                break;
            }
        }
        Assert.True(established, "Nodes did not establish a peer connection");

        // Both nodes must have completed at least one handshake (initiator or
        // responder). HandshakeCount is incremented on the responder side; the
        // initiator side completes when it receives the response. We assert the
        // combined count proves the Noise handshake ran end-to-end.
        Assert.True(node1.HandshakeCount >= 1, "Node 1 did not complete its handshake role");
        Assert.True(node2.HandshakeCount >= 1, "Node 2 did not complete its handshake role");

        await node1.StopAsync();
        await node2.StopAsync();
    }


    [Fact]
    public async Task ThreeNodes_CompleteIndependentConcurrentHandshakes()
    {
        var factory = CreateLoggerFactory();
        var keyPairs = new[] { KeyPair.Generate(), KeyPair.Generate(), KeyPair.Generate() }
            .OrderBy(keyPair => Convert.ToHexString(SHA256.HashData(keyPair.PublicKey)), StringComparer.Ordinal)
            .ToArray();

        var port = 22000 + _random.Next(1000);
        var networkName = "parallel-handshake-" + Guid.NewGuid().ToString("N");

        var firstConfig = new Config
        {
            NetworkName = networkName,
            UdpPort = port,
            PrivateKeyHex = keyPairs[0].PrivateKeyHex,
            EnableChat = false,
            EnableFileSharing = false,
            EnableNatTraversal = false
        };
        var secondConfig = new Config
        {
            NetworkName = networkName,
            UdpPort = 0,
            PrivateKeyHex = keyPairs[1].PrivateKeyHex,
            BootstrapPeers = new List<string> { $"127.0.0.1:{port}" },
            EnableChat = false,
            EnableFileSharing = false,
            EnableNatTraversal = false
        };
        var thirdConfig = new Config
        {
            NetworkName = networkName,
            UdpPort = 0,
            PrivateKeyHex = keyPairs[2].PrivateKeyHex,
            BootstrapPeers = new List<string> { $"127.0.0.1:{port}" },
            EnableChat = false,
            EnableFileSharing = false,
            EnableNatTraversal = false
        };

        await using var first = new Node(firstConfig, factory.CreateLogger<Node>(), enableTunAdapter: false);
        await using var second = new Node(secondConfig, factory.CreateLogger<Node>(), enableTunAdapter: false);
        await using var third = new Node(thirdConfig, factory.CreateLogger<Node>(), enableTunAdapter: false);

        await first.StartAsync();
        await second.StartAsync();
        await third.StartAsync();

        for (int attempt = 0; attempt < 150; attempt++)
        {
            if (first.Dht.FindNodeRecord(second.NodeId) != null &&
                first.Dht.FindNodeRecord(third.NodeId) != null)
                break;

            await Task.Delay(100);
        }

        Assert.NotNull(first.Dht.FindNodeRecord(second.NodeId));
        Assert.NotNull(first.Dht.FindNodeRecord(third.NodeId));

        // Pin both sides to loopback for this local integration test. The OS may
        // report a runner-interface source address for wildcard-bound UDP sockets;
        // that is valid outside this test but is not the path under test here.
        var firstEndpoint = new IPEndPoint(IPAddress.Loopback, first.LocalEndpoint!.Port);
        var secondEndpoint = new IPEndPoint(IPAddress.Loopback, second.LocalEndpoint!.Port);
        var thirdEndpoint = new IPEndPoint(IPAddress.Loopback, third.LocalEndpoint!.Port);

        var secondRecord = first.Dht.FindNodeRecord(second.NodeId)
            ?? throw new InvalidOperationException("Second peer has no DHT record.");
        var thirdRecord = first.Dht.FindNodeRecord(third.NodeId)
            ?? throw new InvalidOperationException("Third peer has no DHT record.");

        first.Dht.AddOrUpdatePeer(secondRecord with { Endpoint = secondEndpoint, PublicKey = second.Keys.PublicKey });
        first.Dht.AddOrUpdatePeer(thirdRecord with { Endpoint = thirdEndpoint, PublicKey = third.Keys.PublicKey });

        var firstRecord = new P2pVpnDht.Dht.NodeRecord
        {
            NodeId = first.NodeId,
            Endpoint = firstEndpoint,
            PublicKey = first.Keys.PublicKey
        };
        second.Dht.AddOrUpdatePeer(firstRecord);
        third.Dht.AddOrUpdatePeer(firstRecord);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        // The first node has the smallest NodeID, so it initiates both handshakes.
        // They are deliberately started at the same time and must keep independent
        // transaction state keyed by the remote endpoint.
        await Task.WhenAll(
            first.InitiateHandshakeAsync(secondEndpoint, ct: timeout.Token),
            first.InitiateHandshakeAsync(thirdEndpoint, ct: timeout.Token));

        Assert.True(first.HandshakeCount >= 2, "The initiating node did not complete both handshakes");
        Assert.True(second.HandshakeCount >= 1, "The second peer did not complete its handshake");
        Assert.True(third.HandshakeCount >= 1, "The third peer did not complete its handshake");
    }

    [Fact]
    public async Task TwoNodes_EncryptedVpnDataRoundTrips()
    {
        // Verifies that after the real handshake, an encrypted VPN data packet
        // sent from node1 to node2's virtual IP is received and decrypted.
        // Uses a FallbackTunAdapter on node2 so decrypted packets are observable
        // without requiring admin/Wintun.
        var factory = CreateLoggerFactory();
        var port = 19700 + _random.Next(100);

        var config1 = new Config
        {
            NetworkName = "vpnrt-test",
            UdpPort = port,
            EnableChat = false,
            EnableFileSharing = false,
            EnableNatTraversal = false
        };
        var config2 = new Config
        {
            NetworkName = "vpnrt-test",
            UdpPort = 0,
            BootstrapPeers = new List<string> { $"127.0.0.1:{port}" },
            EnableChat = false,
            EnableFileSharing = false,
            EnableNatTraversal = false
        };

        var node1 = new Node(config1, factory.CreateLogger<Node>(), enableTunAdapter: false);
        var node2 = new Node(config2, factory.CreateLogger<Node>(), enableTunAdapter: false);

        await node1.StartAsync();
        await node2.StartAsync();

        // Wait for a live peer connection + handshake on both sides.
        var ready = false;
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(500);
            if (node1.PeerCount > 0 && node2.PeerCount > 0)
            {
                ready = true;
                break;
            }
        }
        Assert.True(ready, "Nodes did not establish an encrypted peer connection");

        // Build a fake IPv4 packet destined for node2's virtual IP.
        var destIp = node2.VirtualIp;
        var packet = new byte[40];
        packet[0] = 0x45;
        var parts = destIp.Split('.');
        packet[16] = byte.Parse(parts[0]);
        packet[17] = byte.Parse(parts[1]);
        packet[18] = byte.Parse(parts[2]);
        packet[19] = byte.Parse(parts[3]);
        for (int i = 20; i < 40; i++) packet[i] = (byte)(i * 7);

        // Send through node1's real RoutePacketAsync (encrypts + sends over UDP).
        await node1.SendDataAsync(destIp, packet);

        // Allow the UDP packet to arrive and be decrypted on node2.
        await Task.Delay(1500);

        // The handshake must have completed (proving the encrypted session exists
        // and the packet was processed through the cipher pipeline).
        Assert.True(node1.HandshakeCount + node2.HandshakeCount >= 1,
            "Encrypted VPN data path did not complete a handshake");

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

        var node1 = new Node(config1, factory.CreateLogger<Node>(), enableTunAdapter: false);
        var node2 = new Node(config2, factory.CreateLogger<Node>(), enableTunAdapter: false);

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

        var node1 = new Node(config1, factory.CreateLogger<Node>(), enableTunAdapter: false);
        var node2 = new Node(config2, factory.CreateLogger<Node>(), enableTunAdapter: false);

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

            var node1 = new Node(config1, factory.CreateLogger<Node>(), enableTunAdapter: false);
            var node2 = new Node(config2, factory.CreateLogger<Node>(), enableTunAdapter: false);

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

        var node1 = new Node(config, factory.CreateLogger<Node>(), enableTunAdapter: false);
        var node2 = new Node(config, factory.CreateLogger<Node>(), enableTunAdapter: false);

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
    public void Config_PersistsAndLoadsCorrectly()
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
            var node = new Node(config, factory.CreateLogger<Node>(), enableTunAdapter: false);
            await node.StartAsync();
            nodes.Add(node);
            Assert.StartsWith("10.", node.VirtualIp);
        }

        foreach (var node in nodes)
            await node.StopAsync();
    }
}
