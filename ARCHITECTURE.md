# Architecture Overview

## System Design

P2P VPN is a decentralized VPN application that uses Distributed Hash Table (DHT) and Peer Exchange (PEX) protocols to enable peer-to-peer networking without any central relay servers. Equivalent to Radmin VPN but fully serverless.

## Project Structure

```
P2pVpnDht/
├── Program.cs              # CLI entry point with interactive commands
├── Core/
│   ├── Node.cs             # Main VPN node orchestrator
│   ├── PeerConnection.cs   # Per-peer connection state
│   ├── Config.cs           # Node configuration record
│   ├── NetworkName.cs      # Network name → IP mapping
│   └── PersistentConfig.cs # JSON config persistence
├── Dht/
│   ├── KademliaEngine.cs   # Kademlia DHT protocol (PING/PONG/FIND_NODE/NODES)
│   ├── RoutingTable.cs     # 256 k-buckets routing table
│   ├── KBucket.cs          # Individual k-bucket with LRU eviction
│   ├── Distance.cs         # XOR distance metric
│   └── NodeRecord.cs       # DHT node record
├── Transport/
│   └── UdpTransport.cs     # Async UDP socket transport
├── Crypto/
│   ├── KeyPair.cs          # ECDH P-256 key pair for node identity
│   ├── CipherSession.cs    # AES-256-GCM symmetric encryption
│   └── NoiseHandshake.cs   # ECDH key exchange handshake
├── Pex/
│   ├── PexManager.cs       # Peer exchange protocol
│   └── PeerInfo.cs         # Peer info record
├── Tun/
│   ├── WintunAdapter.cs    # Wintun TUN adapter (P/Invoke) + fallback
│   └── IpPool.cs           # Virtual IP address pool management
└── Bridge/
    └── UiBridge.cs         # WebSocket + HTTP bridge for React UI
```

## Protocol Layers

### Layer 1: Application
- Interactive CLI with commands (status, peers, connect, ping, etc.)
- WebSocket API bridge (port 8765) for React UI
- Persistent JSON configuration

### Layer 2: VPN Core (Node.cs)
- Main orchestrator managing all subsystems
- Peer connection lifecycle management
- Packet routing between TUN ↔ UDP
- Handshake coordination

### Layer 3: Network Services
- **DHT (Kademlia)**: 256 k-buckets, XOR metric, iterative node lookup
- **PEX**: Peer list exchange for faster discovery
- **UDP Transport**: Single async socket for all message types

### Layer 4: Security
- **Identity**: ECDH P-256 keypairs (64-byte public key)
- **Handshake**: ECDH key exchange → HKDF → AES-256-GCM keys
- **Encryption**: AES-256-GCM with 8-byte sequence numbers (replay protection)
- **HKDF**: Key derivation for send/recv session keys

### Layer 5: Transport
- UDP protocol for all communication
- Wintun TUN adapter for IP packet capture (with fallback)
- Virtual IP assignment via network name hash

## Message Protocol

All messages start with a type byte:
- `0x01` — DHT messages (PING/PONG/FIND_NODE/NODES)
- `0x02` — PEX peer exchange
- `0x03` — Encrypted VPN data
- `0x10` — Handshake initiation
- `0x11` — Handshake response

## DHT Protocol

```
┌──────────┐      PING (0x01)       ┌──────────┐
│  Node A  │ ──────────────────────▶│  Node B  │
│          │◀────────────────────── │          │
│          │      PONG (0x02)       │          │
└──────────┘                        └──────────┘

┌──────────┐    FIND_NODE (0x03)    ┌──────────┐
│  Node A  │ ──────────────────────▶│  Node B  │
│          │◀────────────────────── │          │
│          │     NODES (0x04)       │          │
└──────────┘                        └──────────┘
```

### DHT Message Format
```
[type:1] [txid:16] [senderNodeId:32] [payload:var]
```

## Encryption Pipeline

```
Outbound:
  IP Packet → AES-256-GCM encrypt → UDP send

Inbound:
  UDP receive → AES-256-GCM decrypt → IP Packet → TUN write

Handshake:
  Initiator: CreateInitiatorMessage(remotePub) → 64 bytes
  Responder: ProcessInitiatorMessage(initMsg) → 64 bytes
  Both: GetSharedSecret() → 32 bytes → CipherSession.FromSharedSecret()
```

## Virtual IP Assignment

- Network name → SHA-256 hash → subnet prefix `10.{hash[0]}.{hash[1]}.0/24`
- NodeId → host byte (1-254) for uniqueness within subnet
- IPs assigned automatically when peers connect

## Configuration

Default config location: `%APPDATA%/P2pVpnDht/config.json`

```json
{
  "networkName": "default",
  "udpPort": 9876,
  "bootstrapPeers": [],
  "mtu": 1400,
  "dhtRefreshIntervalSec": 30,
  "pexIntervalSec": 15,
  "dhtTimeoutMs": 3000
}
```

## CLI Commands

| Command | Description |
|---------|-------------|
| `status` | Show node status (NodeId, IP, DHT count) |
| `peers` | List all connected peers in a table |
| `connect <ip:port>` | Bootstrap to a remote peer |
| `ping <virtual_ip>` | Send ICMP echo over VPN |
| `network [name]` | Show/change VPN network |
| `stats` | Show detailed statistics |
| `key` | Show cryptographic keys |
| `save` | Save current configuration |
| `quit` | Exit the application |

## CLI Options

```
--network <name>       VPN network name (default: "default")
--port <port>          UDP listening port (default: 9876)
--bootstrap <ip:port>  Bootstrap peer address (repeatable)
--key <hex>            Load existing private key
--debug                Enable debug logging
--defaults             Skip config file, use defaults
```

## License

MIT
