using System;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using P2pVpnDht.Crypto;
using P2pVpnDht.Dht;
using P2pVpnDht.Pex;
using P2pVpnDht.Transport;
using P2pVpnDht.Tun;

namespace P2pVpnDht.Core
{
    public class VpnNode
    {
        private readonly VpnConfig _config;
        private readonly KeyPair _keyPair;
        private readonly byte[] _nodeId;
        private readonly KademliaEngine _dht;
        private readonly PexManager _pex;
        private readonly UdpTransport _transport;
        private readonly WintunAdapter _tunAdapter;
        private readonly CancellationTokenSource _cts;
        private bool _isRunning;

        public string NodeIdHex => Convert.ToHexString(_nodeId);
        public bool IsConnected { get; private set; }
        public int PeerCount { get; private set; }
        public string VirtualIp { get; private set; }

        public VpnNode(VpnConfig config)
        {
            _config = config;
            _keyPair = KeyPair.Generate();
            _nodeId = GenerateNodeId(_keyPair.PublicKey);
            _cts = new CancellationTokenSource();
            
            _transport = new UdpTransport(_config.Port, _nodeId);
            _dht = new KademliaEngine(_nodeId, _config.KBucketSize, _transport);
            _pex = new PexManager(_dht, _config.PexIntervalMs);
            _tunAdapter = new WintunAdapter(_config.NetworkName);
        }

        public async Task StartAsync()
        {
            if (_isRunning) return;
            _isRunning = true;

            try
            {
                // Initialize TUN adapter
                var ipPool = new IpPool(_config.NetworkName);
                _virtualIp = ipPool.AssignIp(_nodeId);
                await _tunAdapter.InitializeAsync(_virtualIp);

                // Start transport
                _transport.OnMessageReceived += HandleMessage;
                await _transport.StartAsync(_cts.Token);

                // Connect to bootstrap peers
                await ConnectToBootstrapPeersAsync();

                // Start background tasks
                _ = DhtRefreshLoopAsync();
                _ = PexLoopAsync();
                _ = PacketRouterLoopAsync();

                IsConnected = true;
                Console.WriteLine($"VPN Node started");
                Console.WriteLine($"  NodeID: {NodeIdHex}");
                Console.WriteLine($"  Virtual IP: {_virtualIp}");
                Console.WriteLine($"  Network: {_config.NetworkName}");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Failed to start VPN node: {ex.Message}");
                throw;
            }
        }

        public void Stop()
        {
            if (!_isRunning) return;
            _isRunning = false;

            _cts.Cancel();
            _transport?.Dispose();
            _tunAdapter?.Dispose();
            Console.WriteLine("VPN Node stopped");
        }

        private byte[] GenerateNodeId(byte[] publicKey)
        {
            using (var sha256 = System.Security.Cryptography.SHA256.Create())
            {
                return sha256.ComputeHash(publicKey);
            }
        }

        private async Task ConnectToBootstrapPeersAsync()
        {
            foreach (var peer in _config.BootstrapPeers)
            {
                try
                {
                    var parts = peer.Split(':');
                    if (parts.Length == 2 && int.TryParse(parts[1], out int port))
                    {
                        await _dht.BootstrapAsync(parts[0], port, _cts.Token);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Failed to connect to bootstrap peer {peer}: {ex.Message}");
                }
            }
        }

        private async Task DhtRefreshLoopAsync()
        {
            while (_isRunning)
            {
                try
                {
                    await Task.Delay(_config.DhtRefreshIntervalMs, _cts.Token);
                    await _dht.RefreshAsync(_cts.Token);
                    PeerCount = _dht.GetPeerCount();
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    Console.WriteLine($"DHT refresh error: {ex.Message}");
                }
            }
        }

        private async Task PexLoopAsync()
        {
            while (_isRunning)
            {
                try
                {
                    await Task.Delay(_config.PexIntervalMs, _cts.Token);
                    await _pex.BroadcastPeersAsync(_cts.Token);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    Console.WriteLine($"PEX error: {ex.Message}");
                }
            }
        }

        private async Task PacketRouterLoopAsync()
        {
            while (_isRunning)
            {
                try
                {
                    var packets = await _tunAdapter.ReadPacketsAsync(_cts.Token);
                    foreach (var packet in packets)
                    {
                        // Route packet to appropriate peer based on destination IP
                        await RoutePacketAsync(packet);
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    Console.WriteLine($"Packet routing error: {ex.Message}");
                }
            }
        }

        private async Task RoutePacketAsync(byte[] packet)
        {
            // Extract destination IP from packet header
            if (packet.Length < 20) return; // IPv4 header is 20 bytes minimum

            var destIpBytes = new byte[4];
            Array.Copy(packet, 16, destIpBytes, 0, 4);
            var destIp = string.Join(".", destIpBytes);

            // Find peer by IP and send packet
            var targetPeer = _dht.FindPeerByIp(destIp);
            if (targetPeer != null)
            {
                await _transport.SendEncryptedPacketAsync(targetPeer, packet, _cts.Token);
            }
        }

        private void HandleMessage(byte[] data, System.Net.IPEndPoint sender)
        {
            try
            {
                if (data.Length < 1) return;

                byte messageType = data[0];
                switch (messageType)
                {
                    case 0x01: // DHT
                        _dht.HandleMessage(data, sender);
                        break;
                    case 0x02: // PEX
                        _pex.HandleMessage(data, sender);
                        break;
                    case 0x03: // VPN Data
                        HandleVpnData(data);
                        break;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Message handling error: {ex.Message}");
            }
        }

        private void HandleVpnData(byte[] data)
        {
            if (data.Length < 33) return; // Type(1) + SeqNum(8) + Nonce(24)
            
            // Decrypt and route packet
            var ciphertext = new byte[data.Length - 33];
            Array.Copy(data, 33, ciphertext, 0, ciphertext.Length);
            
            // TODO: Decrypt using CipherSession and route through TUN
        }
    }
}
