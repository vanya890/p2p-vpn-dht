# Contributing Guide

## Development Setup

1. Clone the repository
2. Open `P2PVPN.Solution.sln` in Visual Studio 2022 or later
3. Restore NuGet packages
4. Build the solution

## Architecture

### Core Module (P2PVPN.Core)
- Node models and interfaces
- Main VPN controller
- Logging infrastructure

### DHT Module (P2PVPN.DHT)
- Kademlia algorithm implementation
- Distributed Hash Table operations
- Peer exchange (PEX) protocol

### Network Module (P2PVPN.Network)
- P2P peer communication
- UDP-based transport
- NAT traversal and hole punching
- Peer statistics and health checks

### Encryption Module (P2PVPN.Encryption)
- RSA-2048 asymmetric encryption
- AES-256-GCM symmetric encryption
- Key derivation functions

### UI Module (P2PVPN.UI)
- WPF desktop application
- Network dashboard
- Peer management interface

## Building

```bash
dotnet build
```

## Running

```bash
cd src/P2PVPN.UI
dotnet run
```

## Testing

```bash
dotnet test
```

## Key Features

- ✅ DHT-based peer discovery
- ✅ P2P direct communication
- ✅ No relay servers required
- ✅ End-to-end encryption
- ✅ NAT hole punching
- ✅ Peer exchange protocol
- ✅ Real-time network monitoring

## Protocol Details

### DHT Operations
- **PING**: Check if node is alive
- **FIND_NODE**: Locate nodes near a target key
- **STORE**: Store a value with TTL
- **FIND_VALUE**: Retrieve values or providers

### Network Communication
- UDP-based unreliable transport
- Custom protocol with handshake
- Heartbeat mechanism for peer health
- Timeout-based peer removal

### Encryption
- RSA for key exchange
- AES-256-GCM for data encryption
- HKDF for session key derivation
- SHA-256 signatures

## Roadmap

- [ ] Virtual network adapter integration
- [ ] TUN/TAP driver for Windows
- [ ] IP packet encapsulation
- [ ] TCP/UDP tunneling
- [ ] DNS resolution over P2P network
- [ ] Application installer (MSI)
- [ ] System tray integration
- [ ] Advanced routing
- [ ] Bandwidth limiting
- [ ] Performance optimization

## License

MIT
