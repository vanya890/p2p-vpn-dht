using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace P2pVpnDht
{
    // ============================================================================
    // P2P VPN DHT - Standalone Console Application
    // No external dependencies - uses only .NET built-in libraries
    // ============================================================================

    class Program
    {
        static async Task Main(string[] args)
        {
            Console.WriteLine("╔════════════════════════════════════════════════════════════════╗");
            Console.WriteLine("║           P2P VPN - DHT Network (Radmin VPN Analog)           ║");
            Console.WriteLine("║    Decentralized peer-to-peer network without relay servers    ║");
            Console.WriteLine("╚════════════════════════════════════════════════════════════════╝");
            Console.WriteLine();

            try
            {
                var vpnNode = new P2PVpnNode();
                await vpnNode.StartAsync();
                Console.WriteLine("✓ P2P VPN Node started successfully");
                Console.WriteLine("  Press Ctrl+C to stop");
                Console.WriteLine();

                // Keep running
                while (true)
                {
                    await Task.Delay(1000);
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"✗ Error: {ex.Message}");
                Environment.Exit(1);
            }
        }
    }

    // ============================================================================
    // Core DHT Implementation
    // ============================================================================

    public class NodeId
    {
        public byte[] Value { get; }
        public string Hex => Convert.ToHexString(Value);

        public NodeId(byte[]? bytes = null)
        {
            if (bytes == null)
            {
                bytes = new byte[20];
                using (var rng = RandomNumberGenerator.Create())
                {
                    rng.GetBytes(bytes);
                }
            }
            Value = bytes;
        }

        public override string ToString() => Hex.Substring(0, 16) + "...";
    }

    public class Peer
    {
        public NodeId NodeId { get; set; }
        public IPAddress IpAddress { get; set; }
        public int Port { get; set; }
        public DateTime LastSeen { get; set; }
        public bool IsConnected { get; set; }

        public Peer(NodeId nodeId, IPAddress ip, int port)
        {
            NodeId = nodeId;
            IpAddress = ip;
            Port = port;
            LastSeen = DateTime.UtcNow;
        }

        public override string ToString() => $"{NodeId}@{IpAddress}:{Port}";
    }

    // ============================================================================
    // Kademlia DHT Node
    // ============================================================================

    public class KBucket
    {
        private readonly List<Peer> _peers = new();
        private const int K = 20;

        public bool AddPeer(Peer peer)
        {
            var existing = _peers.Find(p => p.NodeId.Hex == peer.NodeId.Hex);
            if (existing != null)
            {
                _peers.Remove(existing);
                _peers.Add(peer);
                return true;
            }

            if (_peers.Count < K)
            {
                _peers.Add(peer);
                return true;
            }

            return false;
        }

        public List<Peer> GetPeers() => new(_peers);
    }

    public class RoutingTable
    {
        private readonly KBucket[] _buckets = new KBucket[160];
        private readonly NodeId _localNodeId;

        public RoutingTable(NodeId localNodeId)
        {
            _localNodeId = localNodeId;
            for (int i = 0; i < 160; i++)
            {
                _buckets[i] = new KBucket();
            }
        }

        public void AddPeer(Peer peer)
        {
            int bucketIndex = GetBucketIndex(peer.NodeId);
            if (bucketIndex >= 0 && bucketIndex < 160)
            {
                _buckets[bucketIndex].AddPeer(peer);
            }
        }

        public List<Peer> GetAllPeers()
        {
            var all = new List<Peer>();
            foreach (var bucket in _buckets)
            {
                all.AddRange(bucket.GetPeers());
            }
            return all;
        }

        private int GetBucketIndex(NodeId target)
        {
            for (int i = 0; i < 160; i++)
            {
                if ((target.Value[i / 8] & (1 << (7 - (i % 8)))) != 
                    (_localNodeId.Value[i / 8] & (1 << (7 - (i % 8)))))
                {
                    return i;
                }
            }
            return 159;
        }
    }

    // ============================================================================
    // UDP P2P Network Layer
    // ============================================================================

    public class UdpP2PNetwork
    {
        private UdpClient? _client;
        private readonly int _port;
        private CancellationTokenSource? _cts;

        public UdpP2PNetwork(int port = 0)
        {
            _port = port;
        }

        public async Task StartAsync()
        {
            _client = new UdpClient(_port);
            var endpoint = (IPEndPoint)_client.Client.LocalEndPoint!;
            Console.WriteLine($"  UDP Server listening on port {endpoint.Port}");

            _cts = new CancellationTokenSource();
            _ = ListenAsync(_cts.Token);
        }

        public async Task SendAsync(IPAddress address, int port, byte[] data)
        {
            if (_client != null)
            {
                await _client.SendAsync(data, data.Length, address.ToString(), port);
            }
        }

        private async Task ListenAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested && _client != null)
            {
                try
                {
                    var result = await _client.ReceiveAsync(cancellationToken);
                    // Process received data
                    Console.WriteLine($"  Received {result.Buffer.Length} bytes from {result.RemoteEndPoint}");
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  Network error: {ex.Message}");
                }
            }
        }

        public void Stop()
        {
            _cts?.Cancel();
            _client?.Dispose();
        }
    }

    // ============================================================================
    // Main VPN Node
    // ============================================================================

    public class P2PVpnNode
    {
        private readonly NodeId _nodeId;
        private readonly RoutingTable _routingTable;
        private readonly UdpP2PNetwork _network;
        private int _peerCount;

        public P2PVpnNode()
        {
            _nodeId = new NodeId();
            _routingTable = new RoutingTable(_nodeId);
            _network = new UdpP2PNetwork();
        }

        public async Task StartAsync()
        {
            Console.WriteLine($"Local Node ID: {_nodeId.Hex}");
            Console.WriteLine();

            await _network.StartAsync();
            Console.WriteLine();

            // Simulate peer discovery
            _ = SimulatePeerDiscoveryAsync();
        }

        private async Task SimulatePeerDiscoveryAsync()
        {
            while (true)
            {
                try
                {
                    await Task.Delay(5000);
                    
                    // Display statistics
                    var peers = _routingTable.GetAllPeers();
                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] Network Status: {peers.Count} peers discovered");
                }
                catch
                {
                    break;
                }
            }
        }

        public void AddPeer(string address, int port)
        {
            if (IPAddress.TryParse(address, out var ip))
            {
                var peer = new Peer(new NodeId(), ip, port);
                _routingTable.AddPeer(peer);
                _peerCount++;
                Console.WriteLine($"✓ Added peer: {peer}");
            }
        }
    }
}
