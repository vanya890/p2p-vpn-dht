# Architecture

## Overview

P2P VPN DHT is a fully decentralized VPN application. There are no servers — every node is equal. Nodes discover each other through a Kademlia DHT, exchange peer lists via PEX, establish encrypted tunnels using ECDH key exchange, and route IP traffic through a Wintun TUN adapter.

## System Components

```
┌─────────────────────────────────────────────────────────────┐
│                     Windows Forms Host                      │
│  MainForm (WebView2) ─── TrayIcon (NotifyIcon)             │
├─────────────────────────────────────────────────────────────┤
│                      React UI (Vite)                        │
│         TailwindCSS · Lucide Icons · WebSocket              │
├─────────────────────────────────────────────────────────────┤
│                    UiBridge (WebSocket + HTTP)               │
│          HttpListener on 127.0.0.1:8765                     │
│   WS actions: get_status, connect, chat, send_file, ...     │
│   HTTP: /api/status, /api/peers, /api/config, ...           │
├──────────┬──────────┬──────────┬──────────┬────────────────┤
│          │          │          │          │                  │
│  Kademlia│ PexManager│ChatService│FileShare │  NatTraversal  │
│  Engine  │          │          │ Service  │  + StunClient   │
│          │          │          │          │  + LanDiscovery  │
├──────────┴──────────┴──────────┴──────────┴────────────────┤
│                  Node (Core Orchestrator)                    │
│    peer lifecycle · handshake · routing · IP assignment      │
├─────────────────────────────────────────────────────────────┤
│                     Crypto Layer                             │
│   KeyPair · NoiseHandshake · CipherSession                  │
│   ECDH P-256 · HKDF-SHA256 · AES-256-GCM                   │
├─────────────────────────────────────────────────────────────┤
│                     Transport Layer                          │
│               UdpTransport (single socket)                   │
├─────────────────────────────────────────────────────────────┤
│                     TUN Layer                                │
│   WintunAdapter (P/Invoke) · FallbackTunAdapter · IpPool    │
└─────────────────────────────────────────────────────────────┘
```

## Core (`Core/`)

### Node

`Node` (`Core/Node.cs`) is the central orchestrator. It owns all subsystems and manages the full lifecycle:

- **Startup**: initializes transport, DHT, PEX, TUN adapter, LAN discovery, NAT traversal, chat/file services
- **Message dispatch**: routes incoming UDP packets by type byte to the appropriate handler
- **Connection maintenance**: periodic loop discovers new DHT peers, creates `PeerConnection` entries, initiates handshakes, prunes dead peers
- **Packet routing**: captures TUN packets, encrypts them via `CipherSession`, and sends over UDP

Key properties exposed to the UI bridge: `NodeId`, `VirtualIp`, `PeerCount`, `Connections`, `Dht`, `BytesSent/Received`, `PacketsSent/Received`, `HandshakeCount`, `Uptime`.

### Config

`Config` (`Core/Config.cs`) is a C# `record` with all tunable parameters. `PersistentConfig` (`Core/PersistentConfig.cs`) handles JSON serialization to `%APPDATA%/P2pVpnDht/config.json`.

### NetworkStore

`NetworkStore` (`Core/NetworkStore.cs`) persists the list of known networks across restarts at `%APPDATA%/P2pVpnDht/networks.json`.

### PeerConnection

`PeerConnection` (`Core/PeerConnection.cs`) tracks per-peer state: `NodeRecord`, assigned `VirtualIp`, `ConnectedAt` timestamp, and `IsAlive` (5-minute activity timeout).

## DHT — Kademlia (`Dht/`)

### KademliaEngine

`KademliaEngine` (`Dht/KademliaEngine.cs`) implements the Kademlia protocol with four message types:

| DHT Msg Type | Byte | Direction | Purpose |
|---|---|---|---|
| PING | 0x01 | Request | Liveness check |
| PONG | 0x02 | Response | Acknowledge PING |
| FIND_NODE | 0x03 | Request | Find nodes closest to a target ID |
| NODES | 0x04 | Response | Return closest known nodes |

**Message format** (within the DHT payload, preceded by outer type byte `0x01`):

```
[msgType:1][txid:16][senderNodeId:32][payload:var]
```

- `txid`: 16-byte transaction ID (first 16 bytes of a `Guid`), used to match requests with responses
- `senderNodeId`: 32-byte SHA-256 hash of the sender's public key
- `payload`: message-type-specific data

**Node serialization** in NODES responses:

```
[count:2 BE][entries...] where each entry = [nodeId:32][ip:16][port:2 BE]
```

IPv4 addresses are zero-padded to 16 bytes for wire compatibility.

Pending requests are tracked via `Dictionary<Guid, TaskCompletionSource<byte[]>>` with configurable timeouts (`Config.DhtTimeoutMs`).

### RoutingTable

`RoutingTable` (`Dht/RoutingTable.cs`) is a 256-bucket structure:

- Bucket index = `Distance.GetBucketIndex(XOR(ownNodeId, peerNodeId))`
- Each `KBucket` holds up to K=20 records in a `LinkedList<NodeRecord>` ordered by recency
- Eviction: LRU entry is replaced if it's stale (`IsAlive == false`); otherwise the insert is rejected
- Bucket expansion: for low-index buckets (closer peers), the effective K is increased up to K+10
- `FindNearest(target, count)` sorts all entries by XOR distance and returns the closest

### NodeRecord

`NodeRecord` (`Dht/NodeRecord.cs`) stores: `NodeId` (32 bytes), `Endpoint` (`IPEndPoint`), `LastSeen`, `LastResponded`, `FailedPings`. A node is considered alive if it responded within the last 15 minutes.

### Distance

`Distance` (`Dht/Distance.cs`) provides XOR distance computation, big-endian comparison, and bucket index derivation using `BitOperations.LeadingZeroCount`.

## Peer Exchange (`Pex/`)

`PexManager` (`Pex/PexManager.cs`) periodically broadcasts the full known peer list to all connected peers.

**PEX message format** (outer type byte `0x02`):

```
[count:2 BE][entries...] where each entry = [nodeId:32][ip:16][port:2 BE][lastSeen:4 BE (unix seconds)]
```

Entries are 54 bytes each. The receiver deduplicates by NodeId hex key and skips its own ID.

The broadcast interval is controlled by `Config.PexIntervalSec`.

## Cryptography (`Crypto/`)

### Identity — KeyPair

`KeyPair` (`Crypto/KeyPair.cs`) generates ECDH P-256 key pairs. The 64-byte public key is the raw `(X || Y)` point encoding. The 32-byte private key is `SHA-256(PKCS8-encoded private key)`. `NodeId = SHA-256(PublicKey)`.

### Handshake — NoiseHandshake

`NoiseHandshake` (`Crypto/NoiseHandshake.cs`) implements a simplified Noise IK pattern:

1. **Initiator** calls `CreateInitiatorMessage(remotePubKey64)` → sends its 64-byte public key
2. **Responder** calls `ProcessInitiatorMessage(initMsg)` → stores peer key, returns its own 64-byte public key
3. **Initiator** calls `CompleteInitiator(responseMsg)` → stores responder's key

Both sides then call `GetSharedSecret()`:
- ECDH shared secret = `ECDH.DeriveKeyFromHash(peerPublicKey, SHA256)`
- Session key = `HKDF(SHA256, sharedSecret, 32, info="p2p-vpn-session")`

### Encryption — CipherSession

`CipherSession` (`Crypto/CipherSession.cs`) provides AES-256-GCM symmetric encryption with replay protection.

**Key derivation** from the shared secret:
- `sendKey = HKDF(SHA256, secret, 32, info="p2p-vpn-send")`
- `recvKey = HKDF(SHA256, secret, 32, info="p2p-vpn-recv")`

The initiator uses `(sendKey, recvKey)` and the responder uses `(recvKey, sendKey)`, creating a bidirectional session.

**Encrypted packet format**:

```
[seq:8 BE][nonce:12][tag:16][ciphertext:var]
```

- `seq`: 64-bit big-endian sequence number (incremented per packet, used as nonce)
- `nonce`: 12 bytes (the 8-byte seq zero-padded)
- `tag`: 16-byte AES-GCM authentication tag
- `ciphertext`: encrypted plaintext

Replay protection: `Decrypt` rejects packets with `seq < recvSeq`.

## UDP Transport (`Transport/`)

### UdpTransport

`UdpTransport` (`Transport/UdpTransport.cs`) wraps a single `UdpClient` with:
- 2 MB send/receive buffers
- Async receive loop dispatching to `Func<IPEndPoint, byte[], ValueTask>`
- `ArrayPool<byte>` for buffer management

### NatTraversal + StunClient

`NatTraversal` (`Transport/NatTraversal.cs`) coordinates STUN queries and hole punching:

- `StunClient` sends RFC 5389 STUN Binding Requests to a list of public STUN servers
- Parses `XOR-MAPPED-ADDRESS` (attribute type 0x0020) from the response
- Hole punching: sends `0x50554E43` ("PUNC") magic packets to both external and local endpoints of the remote peer

### LanDiscovery

`LanDiscovery` (`Transport/LanDiscovery.cs`) uses UDP broadcast on port `12480`:
- Broadcasts `"P2PVPN:<listenPort>"` every 3 seconds to `255.255.255.255`
- Listens for broadcasts from other nodes
- On discovery, triggers a DHT bootstrap to the found endpoint

## TUN Adapter (`Tun/`)

### WintunAdapter

`WintunAdapter` (`Tun/WintunAdapter.cs`) creates a Wintun virtual network interface:
- Adapter name: `P2PVPN-{networkName}`
- IP configured via `netsh` to the node's virtual IP with a /24 mask
- Receive loop uses `WintunGetReadWaitEvent` for efficient blocking (no CPU spin)
- Falls back to `FallbackTunAdapter` if wintun is unavailable

### FallbackTunAdapter

`FallbackTunAdapter` (defined in `Tun/WintunAdapter.cs`) uses in-memory queues for testing without a real TUN device.

### IpPool

`IpPool` (`Tun/IpPool.cs`) manages virtual IP assignment:
- Subnet: `10.{SHA256(networkName)[0]}.{SHA256(networkName)[1]}.0/24`
- Host byte: sequential counter starting from a random value (2–200)
- Thread-safe via `ConcurrentDictionary`

### NetworkName

`NetworkName` (`Core/NetworkName.cs`) provides deterministic IP computation from network name + node ID hashes.

## Chat Service (`Features/`)

`ChatService` (`Features/ChatService.cs`) sends text messages over UDP (not through the TUN):
- Serializes sender IP + text with length-prefixed encoding
- Broadcasts to all connected peers via `Node.BroadcastMessageAsync`
- Maintains an in-memory history (max 1000 messages)

## File Share Service (`Features/`)

`FileShareService` (`Features/FileShareService.cs`) provides chunk-based file transfer:
- **Announcement** (type `0x05`): broadcasts file name + size + SHA-256 hash
- **Chunks** (type `0x06`): 4096-byte chunks with a 4-byte big-endian chunk index
- **Done** (type `0x07`): signals transfer completion with total chunk count
- Received files are assembled in a temp directory and moved to the shared directory on completion

## WebSocket Bridge (`Bridge/`)

`UiBridge` (`Bridge/UiBridge.cs`) bridges the .NET backend to the React UI:
- `HttpListener` on `127.0.0.1:8765`
- WebSocket clients receive real-time events (peer connected/disconnected, stats updates every 5 seconds)
- HTTP endpoints serve the built-in React UI from `wwwroot/` and JSON API responses
- All API responses use `camelCase` JSON naming

## React UI (`ui/`)

The frontend is a single-page React application built with Vite and TailwindCSS:

- `useBackend` hook: manages WebSocket connection, auto-reconnects every 3 seconds, sends actions on open
- Components: `Sidebar`, `PeerTable`, `DHTPanel`, `LogPanel`, `SettingsPanel`, `NetworkModal`, `NetworkHeader`, `StatsBar`, `Titlebar`
- All communication is through the WebSocket bridge — no direct HTTP calls from the UI

## Logging (`Logging/`)

`FileLoggerProvider` (`Logging/FileLoggerProvider.cs`) writes rotating log files to `%APPDATA%/P2pVpnDht/logs/`:
- One file per category per day: `{date}_{category}.log`
- Auto-cleans files older than 30 days
- Thread-safe via `object` locking per logger instance

## System Tray (`SystemTray/`)

`TrayIcon` (`SystemTray/TrayIcon.cs`) provides a Windows system tray icon:
- Context menu: Open Console, Status, Copy Virtual IP, Copy Node ID, Exit
- Balloon tips for status information
- Status text updates every 5 seconds (limited to 63 characters)

## Data Flow

### Outbound VPN Packet

```
Application → TUN capture → Node.RoutePacketAsync → CipherSession.Encrypt
→ prepend type 0x03 → UdpTransport.SendAsync → UDP socket → network
```

### Inbound VPN Packet

```
UDP socket → UdpTransport receive → Node.OnMessageReceived
→ type 0x03 → Node.HandleVpnDataAsync → CipherSession.Decrypt → TUN write
```

### Peer Discovery

```
LAN broadcast → LanDiscovery.OnPeerFound → KademliaEngine.BootstrapAsync
→ FIND_NODE iterative lookup → PexManager.BroadcastAsync
→ new NodeRecords added to RoutingTable → ConnectionMaintenanceLoop
→ PeerConnection created → Handshake initiated → CipherSession established
```

## Thread Safety

- `Node._connLock`: protects `_connections`, `_ipToNodeId`, `_cipherSessions`
- `KBucket._lock`: protects the linked list of records
- `RoutingTable._lock`: protects bucket array modifications
- `PexManager._lock`: protects `_knownPeerKeys`
- `ChatService._lock`: protects `_history`
- `FileShareService._lock`: protects `_activeTransfers`, `_incomingTransfers`
- `CipherSession._sendLock` / `_recvLock`: protects sequence counters
- `KademliaEngine._pendingLock`: protects `_pendingRequests`
- `UiBridge._clientsLock`: protects WebSocket client list
- Stats counters use `Interlocked` operations
