# Binary Protocol Specification

The current control protocol uses UDP datagrams. Every message starts with a 1-byte outer type identifier, followed by a type-specific payload. The current implementation is still evolving; DHT and PEX payloads are strict binary formats, while several older feature payloads have not yet been versioned.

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

The complete UDP datagram includes the outer message type:

```
[outerType:1 = 0x01][dhtMsgType:1][txid:16][senderNodeId:32][networkId:32][dhtPayload:var]
```

The `KademliaEngine` builds both the outer `0x01` discriminator and the inner operation code. The receiver removes the outer byte before passing the remaining payload to the DHT engine. A node rejects a packet whose `networkId` does not match before adding the sender to its routing table or processing the transaction.

| Field | Size | Description |
|-------|------|-------------|
| `outerType` | 1 byte | `0x01`, routes the datagram to the DHT handler |
| `dhtMsgType` | 1 byte | DHT operation code (see below) |
| `txid` | 16 bytes | Opaque transaction correlation token |
| `senderNodeId` | 32 bytes | SHA-256 hash of the node's long-term public key |
| `networkId` | 32 bytes | SHA-256 of the exact UTF-8 bytes of the configured network name |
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
[nodeId:32][address:16][port:2 BE]
```

- `count`: number of entries (big-endian `ushort`, maximum 20)
- `nodeId`: 32-byte non-zero node identifier
- `address`: 16 bytes; IPv4 uses the IPv4-mapped IPv6 representation (`::ffff:a.b.c.d`), while IPv6 uses its native 16-byte address
- `port`: 2-byte big-endian non-zero UDP port

Total entry size: 50 bytes. The decoder rejects truncated payloads, trailing bytes, zero NodeIDs, unspecified addresses, and zero ports.

---

## PEX Messages (`0x02`)

Peer Exchange broadcasts the full list of known peers.

### PEX Payload Format

The complete UDP datagram is:

```
[outerType:1 = 0x02][networkId:32][count:2 BE][entries...]
```

Each entry:
```
[nodeId:32][address:16][port:2 BE][lastSeen:4 BE][publicKeyFlag:1][publicKey:64?]
```

| Field | Size | Description |
|-------|------|-------------|
| `outerType` | 1 byte | `0x02`, routes the datagram to the PEX handler |
| `networkId` | 32 bytes | SHA-256 of the exact UTF-8 bytes of the configured network name |
| `count` | 2 bytes | Big-endian entry count, maximum 512 |
| `nodeId` | 32 bytes | Non-zero peer NodeID |
| `address` | 16 bytes | IPv4-mapped IPv6 representation or native IPv6 address |
| `port` | 2 bytes | Non-zero UDP port (big-endian) |
| `lastSeen` | 4 bytes | Unix timestamp in seconds (big-endian) |
| `publicKeyFlag` | 1 byte | `0` means no public key follows; `1` means a 64-byte P-256 public key follows |
| `publicKey` | 64 bytes, optional | Included only when `SHA256(publicKey) == nodeId` |

The fixed portion of an entry is 55 bytes; an entry with a public key is 119 bytes. The decoder rejects unknown flags, invalid identity/key pairs, zero endpoints, truncated entries, and trailing data.

---

The `networkId` is SHA-256 of the exact UTF-8 bytes of the configured network name. A PEX decoder rejects announcements for another network before learning any peer records.

## Network partition identifier

Both DHT and PEX carry a 32-byte `networkId = SHA256(UTF8(NetworkName))`. The current implementation hashes the exact configured string, so names are case-sensitive and whitespace-sensitive. All peers in one logical network must use the same name bytes and the same wire revision.

This value is a **public partition identifier**, not a password, secret, signature, or proof of authorization. It prevents accidental mixing of DHT/PEX records from differently named networks; it does not stop someone who knows the network name from joining or spoofing a NodeID. Authenticated network membership remains a separate release blocker.

The DHT and PEX layouts in this revision are not compatible with older clients that do not carry the 32-byte NetworkId. Upgrade all peers in a network together.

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

1. Read `seq` from bytes 0–7.
2. Verify the nonce matches the sequence number.
3. Check that the sequence is not already present in the 64-packet replay window. This check does not mutate replay state.
4. Extract the nonce, tag, and ciphertext.
5. Authenticate and decrypt with AES-256-GCM using `recvKey`.
6. Only after successful authentication, commit the sequence number to the replay window.

The replay window accepts valid out-of-order datagrams within its 64-packet range. Failed authentication must never advance replay state.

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

Initiator sends a versioned request containing a random correlation identifier and an ephemeral ECDH key.

**Payload:**
```
[version:1 = 0x01][handshakeId:16][ephemeralPublicKey:64]
```

| Field | Size | Description |
|-------|------|-------------|
| `version` | 1 byte | Handshake wire version (`0x01`) |
| `handshakeId` | 16 bytes | Cryptographically random request ID used to correlate the response |
| `ephemeralPublicKey` | 64 bytes | P-256 ephemeral public point, X (32 bytes) followed by Y (32 bytes) |

The initiator is selected deterministically: the peer with the lexicographically smaller 32-byte NodeID initiates. The responder rejects an initiation from a peer that should be waiting.

### Handshake Response (`0x11`)

Responder echoes the request correlation identifier and returns its own ephemeral key.

**Payload:**
```
[version:1 = 0x01][handshakeId:16][ephemeralPublicKey:64]
```

The version and `handshakeId` must match the pending request for the source endpoint. Responses with unknown, expired, or mismatched IDs are ignored.

**Security limitation:** this is still an unauthenticated ephemeral ECDH exchange. The endpoint-to-NodeID association comes from the current DHT record and is not cryptographic proof of identity. The class name `NoiseHandshake` does not mean this is a conforming Noise Protocol Framework handshake. Do not treat this exchange as protection against an active man-in-the-middle attacker.

### Handshake Flow

```
Initiator                              Responder
    │                                      │
    │──── Handshake Init (0x10) ──────────▶│
    │       [version|id|ephemeralKey]       │
    │                                      │
    │◀──── Handshake Response (0x11) ──────│
    │       [version|id|ephemeralKey]       │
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

## STUN Protocol and NAT traversal status

The intended STUN Binding Request format (RFC 8489) is:

```
[msgType:2 BE = 0x0001][msgLength:2 BE = 0][magicCookie:4 = 0x2112A442][transactionId:12]
```

A successful Binding Response uses message type `0x0101`. Its `XOR-MAPPED-ADDRESS` attribute (type `0x0020`) encodes the port by XOR with the most significant 16 bits of the magic cookie (`0x2112`). IPv4 address bytes are XORed with the 32-bit magic cookie; IPv6 address bytes are XORed with the cookie followed by the 96-bit transaction ID.

**Current implementation warning:** the present `StunClient` is not RFC-compliant. It sends `0x0101` as the request type, declares an attribute length without placing that attribute in the request, decodes the mapped port with the wrong half of the cookie, and uses a separate UDP socket from `UdpTransport`. The current hole-punch routine also lacks a complete exchanged candidate set and authenticated connectivity-check state machine. Therefore Internet NAT traversal is not release-ready, even though LAN/bootstrap tests pass.

The legacy hole-punch marker is `0x50554E43` (ASCII "PUNC"). It is not a substitute for ICE connectivity checks.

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
