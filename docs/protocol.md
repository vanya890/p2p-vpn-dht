# Binary Protocol Specification

All communication happens over a single UDP socket. Every message starts with a 1-byte type identifier, followed by a type-specific payload.

## Message Types

| Byte | Name | Handler | Direction | Description |
|------|------|---------|-----------|-------------|
| `0x01` | DHT | `KademliaEngine.HandleMessageAsync` | Bidirectional | Kademlia DHT messages |
| `0x02` | PEX | `PexManager.HandleMessageAsync` | Bidirectional | Peer exchange |
| `0x03` | VPN Data | `Node.HandleVpnDataAsync` | Bidirectional | Encrypted tunnel data |
| `0x04` | Chat | `ChatService.HandleMessage` | Bidirectional | Text chat messages |
| `0x05` | File Announce | `FileShareService.HandleMessage` | Broadcast | File sharing announcement |
| `0x06` | File Chunk | `FileShareService.HandleMessage` | Unicast | File data chunk |
| `0x07` | File Done | `FileShareService.HandleMessage` | Unicast | File transfer complete |
| `0x10` | Handshake Init | `Node.HandleHandshakeInitAsync` | Unicast | ECDH handshake initiation |
| `0x11` | Handshake Response | `Node.HandleHandshakeResponseAsync` | Unicast | ECDH handshake response |
| `0x20` | NAT Ping | `Node.HandleNatPing` | Bidirectional | NAT reachability probe |
| `0x21` | NAT Pong | (handled inline) | Bidirectional | NAT ping response |

## Outer Packet Format

```
[type:1][payload:var]
```

The type byte is always `data[0]`. The payload starts at `data[1]`.

---

## DHT Messages (`0x01`)

The DHT payload wraps Kademlia-specific message types.

### DHT Payload Format

```
[dhtMsgType:1][txid:16][senderNodeId:32][dhtPayload:var]
```

| Field | Size | Description |
|-------|------|-------------|
| `dhtMsgType` | 1 byte | DHT message type (see below) |
| `txid` | 16 bytes | Transaction ID (first 16 bytes of a `Guid`) |
| `senderNodeId` | 32 bytes | SHA-256 hash of the sender's public key |
| `dhtPayload` | var | Message-type-specific data |

### DHT Sub-Types

#### PING (`0x01`)

Request to check if a node is alive.

**Request payload** (after DHT header):
```
(empty)
```

**Expected response:** PONG with matching `txid`.

#### PONG (`0x02`)

Response to PING.

**Payload** (after DHT header):
```
(extra:var)
```

Typically empty. The pending request `TaskCompletionSource` is resolved when a PONG with a matching `txid` arrives.

#### FIND_NODE (`0x03`)

Request to find nodes closest to a target NodeId.

**Payload** (after DHT header):
```
[targetNodeId:32]
```

**Expected response:** NODES with matching `txid`.

#### NODES (`0x04`)

Response containing closest known nodes.

**Payload** (after DHT header):
```
[count:2 BE][entries...]
```

Each entry:
```
[nodeId:32][ip:16][port:2 BE]
```

- `count`: number of entries (big-endian `ushort`)
- `nodeId`: 32-byte node identifier
- `ip`: 16 bytes (IPv4 zero-padded to 16 bytes for wire format)
- `port`: 2-byte big-endian port number

Total entry size: 50 bytes.

---

## PEX Messages (`0x02`)

Peer Exchange broadcasts the full list of known peers.

### PEX Payload Format

```
[count:2 BE][entries...]
```

Each entry:
```
[nodeId:32][ip:16][port:2 BE][lastSeen:4 BE]
```

| Field | Size | Description |
|-------|------|-------------|
| `nodeId` | 32 bytes | Peer's NodeId |
| `ip` | 16 bytes | IPv4 address (zero-padded) |
| `port` | 2 bytes | UDP port (big-endian) |
| `lastSeen` | 4 bytes | Unix timestamp (seconds, big-endian) |

Total entry size: 54 bytes.

---

## VPN Data Messages (`0x03`)

Encrypted tunnel traffic between peers.

### VPN Data Payload Format

```
[encrypted:var]
```

The `encrypted` field is a `CipherSession.Encrypt()` output.

### Encrypted Packet Format (AES-256-GCM)

```
[seq:8 BE][nonce:12][tag:16][ciphertext:var]
```

| Field | Size | Description |
|-------|------|-------------|
| `seq` | 8 bytes | 64-bit big-endian sequence number (monotonically increasing) |
| `nonce` | 12 bytes | AES-GCM nonce (12 bytes, constructed from the 8-byte seq) |
| `tag` | 16 bytes | AES-GCM authentication tag |
| `ciphertext` | var | Encrypted plaintext (same length as original) |

Minimum encrypted packet size: 36 bytes (for empty plaintext).

### Decryption

1. Read `seq` from bytes 0–7
2. Verify `seq >= recvSeq` (replay protection)
3. Extract `nonce` from bytes 8–19
4. Extract `tag` from bytes 20–35
5. Decrypt `ciphertext` (bytes 36+) using AES-256-GCM with `recvKey`
6. Advance `recvSeq = seq + 1`

---

## Chat Messages (`0x04`)

In-band text messaging between peers (sent via UDP, not through the TUN).

### Chat Payload Format

```
[version:2 BE][senderLen:2 BE][senderIp:var][textLen:2 BE][text:var]
```

| Field | Size | Description |
|-------|------|-------------|
| `version` | 2 bytes | Protocol version (currently `0x0001`, big-endian) |
| `senderLen` | 2 bytes | Length of sender IP string (big-endian) |
| `senderIp` | var | Sender's virtual IP as UTF-8 string |
| `textLen` | 2 bytes | Length of message text (big-endian) |
| `text` | var | Message text as UTF-8 string |

---

## File Sharing Messages

### File Announce (`0x05`)

Broadcast to all peers when a file is shared.

**Payload:**
```
[version:2 BE][fileSize:8 BE][nameLen:2 BE][fileName:var][fileHash:var]
```

| Field | Size | Description |
|-------|------|-------------|
| `version` | 2 bytes | Protocol version (`0x0001`) |
| `fileSize` | 8 bytes | File size in bytes (big-endian) |
| `nameLen` | 2 bytes | Length of file name (big-endian) |
| `fileName` | var | File name as UTF-8 string |
| `fileHash` | var | SHA-256 hash of file contents as hex string (remaining bytes) |

Minimum size: 13 bytes (for empty name and hash).

### File Chunk (`0x06`)

Unicast transfer of a single data chunk.

**Payload:**
```
[chunkIndex:4 BE][data:var]
```

| Field | Size | Description |
|-------|------|-------------|
| `chunkIndex` | 4 bytes | Zero-based chunk index (big-endian) |
| `data` | var | Chunk data (up to 4096 bytes) |

### File Done (`0x07`)

Signals completion of a file transfer.

**Payload:**
```
[totalChunks:4 BE]
```

| Field | Size | Description |
|-------|------|-------------|
| `totalChunks` | 4 bytes | Total number of chunks sent (big-endian) |

---

## Handshake Messages

### Handshake Init (`0x10`)

Initiator sends its public key to start an ECDH key exchange.

**Payload:**
```
[publicKey:64]
```

| Field | Size | Description |
|-------|------|-------------|
| `publicKey` | 64 bytes | ECDH P-256 public key (X: 32 bytes \|\| Y: 32 bytes) |

### Handshake Response (`0x11`)

Responder sends its public key back.

**Payload:**
```
[publicKey:64]
```

Same format as the init message.

### Handshake Flow

```
Initiator                              Responder
    │                                      │
    │──── Handshake Init (0x10) ──────────▶│
    │       [initiatorPubKey:64]            │
    │                                      │
    │◀──── Handshake Response (0x11) ──────│
    │       [responderPubKey:64]            │
    │                                      │
    │  Both derive shared secret:          │
    │  ECDH(initPriv, responderPub)        │
    │  → HKDF → sendKey, recvKey          │
    │                                      │
    │──── VPN Data (0x03) ────────────────▶│
    │◀─── VPN Data (0x03) ────────────────│
```

### Key Derivation

1. ECDH shared secret: `ECDiffieHellman.DeriveKeyFromHash(peerPublicKey, SHA256)`
2. Session key: `HKDF(SHA256, sharedSecret, 32, salt=null, info="p2p-vpn-session")`
3. Send key: `HKDF(SHA256, sessionKey, 32, salt=null, info="p2p-vpn-send")`
4. Receive key: `HKDF(SHA256, sessionKey, 32, salt=null, info="p2p-vpn-recv")`

The initiator uses `(sendKey, recvKey)` and the responder uses `(recvKey, sendKey)`.

---

## NAT Traversal Messages

### NAT Ping (`0x20`)

Probe to determine if a peer is reachable through NAT.

**Payload:**
```
[probeData:var]
```

Arbitrary data (typically empty or a small nonce).

### NAT Pong (`0x21`)

Response to NAT Ping. The response echoes the probe data.

**Payload:**
```
[probeData:var]
```

Same data as the ping, allowing the sender to confirm the endpoint mapping.

---

## STUN Protocol (External)

The `StunClient` implements RFC 5389 STUN Binding Requests for NAT traversal. This is not part of the P2P VPN wire protocol but is used internally for endpoint discovery.

### STUN Binding Request

```
[msgType:2 BE = 0x0101][msgLength:2 BE = 0x0008][magicCookie:4 = 0x2112A442][txId:12]
```

### STUN Binding Response

Parsed for the `XOR-MAPPED-ADDRESS` attribute (type `0x0020`):
- Port is XOR'd with `0x2112`
- IP bytes are XOR'd with the magic cookie bytes from the request

### Hole Punching

UDP hole punching uses a magic value `0x50554E43` (ASCII "PUNC") sent as an 8-byte packet to both the STUN-discovered external endpoint and the known local endpoint of the remote peer.

---

## LAN Discovery (External)

LAN discovery uses UDP broadcast on a separate port (`12480`), not the main VPN socket.

### Broadcast Format

```
"P2PVPN:<listenPort>" (UTF-8 string)
```

Example: `"P2PVPN:9876"` — indicates a P2P VPN node listening on UDP port 9876.

Nodes respond implicitly by broadcasting their own presence. The `LanDiscovery` component triggers a DHT bootstrap to any newly discovered LAN peer.

---

## Constants Reference

| Constant | Value | Description |
|----------|-------|-------------|
| Default UDP port | `9876` | Main communication socket |
| Default UI bridge port | `8765` | WebSocket + HTTP API |
| LAN broadcast port | `12480` | LAN peer discovery |
| STUN port | `3478` | Standard STUN server port |
| UDP buffer size | 2 MB | Socket send/receive buffers |
| File chunk size | 4096 bytes | File transfer chunk size |
| Wintun session capacity | 262144 | Ring buffer capacity |
| DHT k-bucket size | 20 | Max nodes per k-bucket |
| DHT refresh limit | 50 | Max peers refreshed per cycle |
| Node alive timeout | 15 minutes | DHT node liveness |
| Peer alive timeout | 5 minutes | Connection liveness |
| Max chat history | 1000 messages | ChatService buffer limit |
| Log retention | 30 days | FileLogger auto-cleanup |
