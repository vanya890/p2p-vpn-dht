# Architecture Overview

## System Design

P2P VPN is a decentralized VPN application that uses Distributed Hash Table (DHT) and Peer Exchange (PEX) protocols to enable peer-to-peer networking without any central relay servers.

## Components

```
┌─────────────────────────────────────────────────────┐
│           P2P VPN Application (Windows)             │
└────────────────────┬────────────────────────────────┘
                     │
        ┌────────────┼────────────┐
        │            │            │
    ┌───▼──┐    ┌───▼───┐   ┌───▼────┐
    │ DHT  │    │Network│   │Encrypt │
    │      │    │       │   │        │
    └──────┘    └───────┘   └────────┘
        │            │            │
        └────────────┼────────────┘
                     │
        ┌────────────▼────────────┐
        │   P2P Network (UDP)     │
        │   NAT Traversal         │
        └────────────────────────┘
```

## Protocol Layers

### Layer 1: Application
- WPF UI Dashboard
- Peer Management
- Network Statistics
- Configuration

### Layer 2: VPN Core
- `P2PVpnController` - Main coordination
- Session management
- Encryption negotiation
- Data routing

### Layer 3: Network Services
- DHT (Distributed Hash Table)
  - Kademlia algorithm
  - Peer discovery
  - Value storage
  - Peer exchange (PEX)
  
- P2P Network
  - Peer-to-peer UDP communication
  - Connection management
  - Health checks
  - Peer statistics

### Layer 4: Security
- Asymmetric encryption (RSA-2048)
- Symmetric encryption (AES-256-GCM)
- Digital signatures (SHA-256)
- Key derivation (HKDF-SHA256)

### Layer 5: Transport
- UDP protocol
- NAT hole punching
- Peer-to-peer direct connection
- Connection timeout handling

## Kademlia DHT

The Kademlia DHT is organized into 160 k-buckets, one for each bit position in the 160-bit node ID.

### K-Bucket Organization
- Each bucket holds up to k=20 nodes
- Nodes are ordered by last-seen time
- Least recently used nodes can be evicted
- Distance calculated as XOR metric

### DHT Operations

1. **PING** - Check node availability
2. **FIND_NODE** - Locate nodes near a target key
3. **STORE** - Store a value with TTL
4. **FIND_VALUE** - Retrieve values or providers

## Peer Exchange (PEX)

PEX allows peers to share their peer lists with each other, improving network connectivity and robustness.

### PEX Protocol
- Message format: version + peer count + peer list
- Peer serialization: node ID + IP + port + timestamp
- Max 100 peers per message
- Periodic peer list updates

## NAT Traversal

The application uses UDP hole punching to establish peer-to-peer connections through NAT firewalls.

### Process
1. Bootstrap peer connects directly
2. Node A sends packet to Node B through NAT
3. Node B receives packet from Node A's source port
4. NAT learns mapping and allows reverse traffic
5. Direct P2P connection established

## Security

### Encryption Pipeline
```
Plain Data
    │
    ├─ AES-256-GCM encrypt (symmetric)
    │
    ├─ RSA-2048 encrypt (key, asymmetric)
    │
    ├─ Sign with SHA-256
    │
    └─ UDP transport
```

### Configuration
- K-bucket size: 20 nodes
- Alpha (concurrent lookups): 3
- Node ID size: 160 bits (20 bytes)
- TTL (time-to-live): 3600 seconds
- Peer timeout: 120 seconds
- RSA key size: 2048 bits
- AES key size: 256 bits

## License

MIT
