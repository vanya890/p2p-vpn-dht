using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using P2PVPN.Core.Models;
using P2PVPN.Core.Interfaces;
using P2PVPN.DHT;
using P2PVPN.Network;

namespace P2PVPN.Core
{
    /// <summary>
    /// Main P2P VPN controller coordinating DHT, P2P Network, and Encryption
    /// </summary>
    public class P2PVpnController
    {
        private readonly IDhtNode _dhtNode;
        private readonly IP2PNetwork _p2pNetwork;
        private readonly IEncryptionProvider _encryptionProvider;
        private readonly ILogger _logger;
        private bool _initialized;

        public NodeId LocalNodeId => _dhtNode.LocalNodeId;
        public bool IsInitialized => _initialized;

        public P2PVpnController(
            IDhtNode dhtNode,
            IP2PNetwork p2pNetwork,
            IEncryptionProvider encryptionProvider,
            ILogger? logger = null)
        {
            _dhtNode = dhtNode ?? throw new ArgumentNullException(nameof(dhtNode));
            _p2pNetwork = p2pNetwork ?? throw new ArgumentNullException(nameof(p2pNetwork));
            _encryptionProvider = encryptionProvider ?? throw new ArgumentNullException(nameof(encryptionProvider));
            _logger = logger ?? new ConsoleLogger("VPN");
            _initialized = false;
        }

        /// <summary>
        /// Initialize the P2P VPN controller
        /// </summary>
        public async Task InitializeAsync()
        {
            if (_initialized)
                return;

            try
            {
                _logger.Info("Initializing P2P VPN Controller...");

                // Initialize DHT
                await _dhtNode.InitializeAsync();
                _logger.Info("DHT Node initialized");

                // Initialize P2P Network
                await _p2pNetwork.InitializeAsync();
                _logger.Info("P2P Network initialized");

                // Subscribe to network events
                _p2pNetwork.PeerConnected += OnPeerConnected;
                _p2pNetwork.PeerDisconnected += OnPeerDisconnected;
                _p2pNetwork.DataReceived += OnDataReceived;

                // Connect to bootstrap nodes
                await ConnectToBootstrapNodesAsync();

                _initialized = true;
                _logger.Info("P2P VPN Controller initialized successfully");
            }
            catch (Exception ex)
            {
                _logger.Error("Failed to initialize P2P VPN Controller", ex);
                throw;
            }
        }

        /// <summary>
        /// Connect to a peer by Node ID
        /// </summary>
        public async Task<bool> ConnectToPeerAsync(NodeId peerId)
        {
            if (!_initialized)
                throw new InvalidOperationException("Controller not initialized");

            try
            {
                // Look up peer in DHT
                var peers = await _dhtNode.FindNodeAsync(peerId.Bytes, 1);
                
                if (peers.Count == 0)
                {
                    _logger.Warning($"Peer {peerId} not found in DHT");
                    return false;
                }

                var peer = peers.First();
                var result = await _p2pNetwork.ConnectToPeerAsync(peer);

                if (result)
                    _logger.Info($"Connected to peer {peerId}");
                else
                    _logger.Warning($"Failed to connect to peer {peerId}");

                return result;
            }
            catch (Exception ex)
            {
                _logger.Error($"Error connecting to peer {peerId}", ex);
                return false;
            }
        }

        /// <summary>
        /// Send encrypted data to a peer
        /// </summary>
        public async Task<bool> SendDataToPeerAsync(PeerNode peer, byte[] data)
        {
            if (!_initialized)
                throw new InvalidOperationException("Controller not initialized");

            try
            {
                // For now, send unencrypted data
                // TODO: Implement peer key exchange and encryption
                return await _p2pNetwork.SendDataAsync(peer, data);
            }
            catch (Exception ex)
            {
                _logger.Error($"Error sending data to peer {peer}", ex);
                return false;
            }
        }

        /// <summary>
        /// Get all connected peers
        /// </summary>
        public IEnumerable<PeerNode> GetConnectedPeers()
        {
            return _p2pNetwork.GetConnectedPeers();
        }

        /// <summary>
        /// Get network statistics
        /// </summary>
        public NetworkStats GetNetworkStats()
        {
            var stats = new NetworkStats
            {
                LocalNodeId = _dhtNode.LocalNodeId,
                ConnectedPeersCount = _p2pNetwork.GetConnectedPeers().Count(),
                RoutingTableSize = GetRoutingTableSize(),
                TotalBytesSent = 0,
                TotalBytesReceived = 0,
                Timestamp = DateTime.UtcNow
            };

            return stats;
        }

        /// <summary>
        /// Shutdown the P2P VPN controller
        /// </summary>
        public async Task ShutdownAsync()
        {
            if (!_initialized)
                return;

            try
            {
                _logger.Info("Shutting down P2P VPN Controller...");

                _p2pNetwork.PeerConnected -= OnPeerConnected;
                _p2pNetwork.PeerDisconnected -= OnPeerDisconnected;
                _p2pNetwork.DataReceived -= OnDataReceived;

                await _p2pNetwork.ShutdownAsync();
                await _dhtNode.ShutdownAsync();

                _initialized = false;
                _logger.Info("P2P VPN Controller shutdown complete");
            }
            catch (Exception ex)
            {
                _logger.Error("Error during shutdown", ex);
            }
        }

        private async Task ConnectToBootstrapNodesAsync()
        {
            var bootstrapNodes = _dhtNode.GetBootstrapNodes();

            foreach (var bootstrapNode in bootstrapNodes)
            {
                try
                {
                    await _p2pNetwork.ConnectToPeerAsync(bootstrapNode);
                }
                catch (Exception ex)
                {
                    _logger.Warning($"Failed to connect to bootstrap node {bootstrapNode}", ex);
                }
            }
        }

        private void OnPeerConnected(object? sender, Network.IP2PNetwork.PeerEventArgs e)
        {
            _logger.Info($"Peer connected: {e.Peer}");
        }

        private void OnPeerDisconnected(object? sender, Network.IP2PNetwork.PeerEventArgs e)
        {
            _logger.Info($"Peer disconnected: {e.Peer}");
        }

        private void OnDataReceived(object? sender, Network.IP2PNetwork.PeerDataEventArgs e)
        {
            _logger.Debug($"Data received from {e.Peer}: {e.Data.Length} bytes");
        }

        private int GetRoutingTableSize()
        {
            // TODO: Expose routing table size from DHT
            return 0;
        }
    }

    /// <summary>
    /// Network statistics
    /// </summary>
    public class NetworkStats
    {
        public NodeId LocalNodeId { get; set; } = null!;
        public int ConnectedPeersCount { get; set; }
        public int RoutingTableSize { get; set; }
        public long TotalBytesSent { get; set; }
        public long TotalBytesReceived { get; set; }
        public DateTime Timestamp { get; set; }
    }
}
