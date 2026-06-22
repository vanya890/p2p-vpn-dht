# P2P VPN DHT

A decentralized peer-to-peer VPN for Windows built on Kademlia DHT and Peer Exchange (PEX). No relay servers, no central infrastructure — nodes discover each other directly.

## Features

- **Decentralized peer discovery** — Kademlia DHT with 256 k-buckets and XOR distance metric
- **Peer Exchange (PEX)** — automatic peer list propagation across the network
- **End-to-end encryption** — ECDH P-256 key exchange, HKDF key derivation, AES-256-GCM tunnel encryption
- **TUN adapter** — Wintun virtual network interface for transparent IP routing
- **LAN discovery** — automatic peer detection on local networks via UDP broadcast
- **NAT traversal** — STUN-based external endpoint discovery and UDP hole punching
- **WebSocket bridge** — real-time JSON API for the React-based UI
- **Built-in chat** — in-band text messaging between peers over the VPN
- **File sharing** — chunk-based file transfer with progress tracking
- **System tray** — runs in background with status monitoring
- **Network isolation** — each network name maps to a unique /24 subnet via SHA-256 hashing

## Architecture

```
┌───────────────────────────────────────────────────────┐
│                   React UI (Vite + Tailwind)          │
│               WebSocket / HTTP (port 8765)            │
├───────────────────────────────────────────────────────┤
│                    UiBridge                            │
│          WebSocket + HTTP → Node commands              │
├────────────┬────────────┬──────────┬──────────────────┤
│  DHT       │   PEX      │  Chat /  │  File Share      │
│ Kademlia   │ Manager    │  Service │  Service         │
├────────────┴────────────┴──────────┴──────────────────┤
│              Node (Core Orchestrator)                  │
│    Peer connections · Handshakes · Routing · Stats     │
├───────────────────────────────────────────────────────┤
│  Crypto Layer: NoiseHandshake · CipherSession · KeyPair│
├───────────────────────────────────────────────────────┤
│  Transport: UdpTransport · NatTraversal · LanDiscovery │
├───────────────────────────────────────────────────────┤
│  TUN: WintunAdapter · FallbackTunAdapter · IpPool      │
└───────────────────────────────────────────────────────┘
```

## How It Works

1. Each node generates an ECDH P-256 key pair; NodeID = SHA-256(public key)
2. The node connects to configured bootstrap peers via UDP
3. Kademlia DHT performs iterative `FIND_NODE` lookups to discover peers
4. PEX periodically broadcasts known peer lists to connected nodes
5. LAN discovery broadcasts on the local subnet for zero-config peering
6. A Noise-style ECDH handshake establishes per-peer AES-256-GCM sessions
7. The Wintun TUN adapter captures IP packets, encrypts, and routes them over UDP
8. Virtual IPs are assigned from a /24 subnet derived from the network name hash

## Requirements

- Windows 10/11 (x64)
- .NET 8.0 Runtime
- WebView2 Runtime (for GUI)
- Administrator privileges (for Wintun TUN adapter)

## Installation

```bash
dotnet publish -c Release -r win-x64 --self-contained
```

Or use the pre-built binary from the `publish/` directory.

## Usage

```bash
# Start with default config
P2pVpnDht.exe

# Create a named network
P2pVpnDht.exe --network myteam

# Connect to a remote peer
P2pVpnDht.exe --network myteam --bootstrap 192.168.1.100:9876

# Use an existing private key (persistent identity)
P2pVpnDht.exe --network myteam --key <hex-encoded-private-key>

# Multiple bootstrap peers
P2pVpnDht.exe --network myteam --bootstrap 10.0.0.1:9876 --bootstrap 10.0.0.2:9876
```

### CLI Arguments

| Flag | Short | Description |
|------|-------|-------------|
| `--network <name>` | `-n` | VPN network name (all peers on the same name form a network) |
| `--port <port>` | `-p` | UDP listening port |
| `--bootstrap <ip:port>` | `-b` | Bootstrap peer address (repeatable) |
| `--key <hex>` | `-k` | Private key hex for persistent identity |
| `--debug` | | Enable debug logging |
| `--defaults` | | Skip config file, use built-in defaults |

## Building from Source

### Backend (C#)

```bash
dotnet restore
dotnet build -c Release
```

### Frontend (React UI)

```bash
cd ui
npm install
npm run build
```

The UI build output is copied to the backend's `wwwroot/` directory automatically via the `.csproj` configuration.

### Running Tests

```bash
dotnet test
```

## Configuration

Configuration is stored at `%APPDATA%/P2pVpnDht/config.json` and is managed by `PersistentConfig`. The `Config` record (`P2pVpnDht.Core.Config`) contains:

| Property | Default | Description |
|----------|---------|-------------|
| `NetworkName` | `"default"` | VPN network name |
| `UdpPort` | `9876` | UDP listening port |
| `BootstrapPeers` | `[]` | List of bootstrap peer endpoints |
| `Mtu` | `1400` | Virtual adapter MTU |
| `DhtRefreshIntervalSec` | `60` | DHT routing table refresh interval |
| `PexIntervalSec` | `30` | Peer exchange broadcast interval |
| `DhtTimeoutMs` | `3000` | DHT query timeout |
| `MaxPeers` | `200` | Maximum routing table size |
| `EnableNatTraversal` | `true` | Enable STUN-based NAT traversal |
| `EnableEncryption` | `true` | Enable tunnel encryption |
| `EnableChat` | `true` | Enable built-in chat |
| `EnableFileSharing` | `true` | Enable file sharing |

## Documentation

- [Architecture](docs/architecture.md) — detailed system design
- [WebSocket API](docs/api.md) — complete API reference
- [Binary Protocol](docs/protocol.md) — wire protocol specification
- [Contributing](docs/contributing.md) — development guide

## License

MIT
