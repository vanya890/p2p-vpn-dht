# WebSocket & HTTP API Reference

The `UiBridge` (`P2pVpnDht.Bridge.UiBridge`) exposes both a WebSocket interface and HTTP REST endpoints on `127.0.0.1:8765`. All JSON responses use `camelCase` property naming.

## WebSocket API

Connect to `ws://127.0.0.1:8765`. Send JSON text messages with an `action` field. The server responds with the result of that action. Events are pushed periodically or on state changes.

### Request Format

```json
{
  "action": "<action_name>",
  ...additional fields depending on action
}
```

### Response Format

All action responses are JSON objects. Errors return `{ "error": "<message>" }`.

### Server-Push Events

Events are pushed as JSON objects with an `event` field:

```json
{
  "event": "<event_type>",
  "data": { ... },
  "timestamp": "2025-01-01T00:00:00Z"
}
```

---

## Actions

### `get_status`

Returns the current node status.

**Response:**
```json
{
  "nodeId": "a1b2c3d4e5f67890",
  "virtualIp": "10.42.17.5",
  "network": "myteam",
  "peerCount": 3,
  "dhtCount": 12,
  "udpPort": 9876
}
```

| Field | Type | Description |
|-------|------|-------------|
| `nodeId` | string | First 16 hex chars of SHA-256(publicKey) |
| `virtualIp` | string | Node's virtual IP address |
| `network` | string | Current network name |
| `peerCount` | number | Connected peer count |
| `dhtCount` | number | Total nodes in the DHT routing table |
| `udpPort` | number | UDP listening port |

---

### `get_peers`

Returns the list of connected peers.

**Response:**
```json
[
  {
    "nodeId": "a1b2c3d4e5f67890",
    "virtualIp": "10.42.17.6",
    "endpoint": "192.168.1.50:9876",
    "isAlive": true,
    "connectedAt": "2025-01-01T12:00:00Z"
  }
]
```

| Field | Type | Description |
|-------|------|-------------|
| `nodeId` | string | First 16 hex chars of peer's NodeId |
| `virtualIp` | string | Peer's virtual IP |
| `endpoint` | string | Peer's UDP `ip:port` |
| `isAlive` | boolean | Whether the peer responded recently |
| `connectedAt` | string | ISO 8601 timestamp of initial connection |

---

### `get_config`

Returns the current node configuration.

**Response:**
```json
{
  "networkName": "myteam",
  "udpPort": 9876,
  "mtu": 1400,
  "debugLogging": false,
  "bootstrapPeers": ["192.168.1.100:9876"]
}
```

---

### `get_dht`

Returns the DHT routing table contents.

**Response:**
```json
{
  "totalPeers": 15,
  "peers": [
    {
      "nodeId": "a1b2c3d4e5f67890",
      "endpoint": "192.168.1.50:9876",
      "isAlive": true,
      "lastSeen": "2025-01-01T12:00:00Z"
    }
  ]
}
```

| Field | Type | Description |
|-------|------|-------------|
| `totalPeers` | number | Total nodes in routing table |
| `peers[].lastSeen` | string | ISO 8601 timestamp of last activity |

---

### `get_stats`

Returns tunnel statistics.

**Response:**
```json
{
  "bytesSent": 1048576,
  "bytesReceived": 2097152,
  "packetsSent": 5000,
  "packetsReceived": 4500,
  "handshakeCount": 3,
  "uptime": 3600,
  "externalEndpoint": "203.0.113.50:9876"
}
```

| Field | Type | Description |
|-------|------|-------------|
| `bytesSent` | number | Total bytes sent (including protocol overhead) |
| `bytesReceived` | number | Total bytes received |
| `packetsSent` | number | Total UDP packets sent |
| `packetsReceived` | number | Total UDP packets received |
| `handshakeCount` | number | Completed handshakes since start |
| `uptime` | number | Uptime in seconds |
| `externalEndpoint` | string\|null | STUN-discovered external endpoint |

---

### `get_networks`

Returns the list of known (saved) networks.

**Response:**
```json
{
  "networks": ["myteam", "office", "home"]
}
```

---

### `connect`

Initiates a DHT bootstrap to a remote peer.

**Request:**
```json
{
  "action": "connect",
  "address": "192.168.1.100:9876"
}
```

**Response:**
```json
{
  "ok": true,
  "message": "Connecting to 192.168.1.100:9876"
}
```

---

### `ping`

Sends a ping (28-byte payload) to a peer by virtual IP.

**Request:**
```json
{
  "action": "ping",
  "ip": "10.42.17.6"
}
```

**Response:**
```json
{ "ok": true }
```

---

### `chat`

Sends a chat message to all connected peers.

**Request:**
```json
{
  "action": "chat",
  "text": "Hello, everyone!"
}
```

**Response:**
```json
{
  "ok": true,
  "text": "Hello, everyone!"
}
```

Returns `{ "error": "no text" }` if text is empty.

---

### `share`

Announces a file to all connected peers (broadcast only, does not send data).

**Request:**
```json
{
  "action": "share",
  "path": "C:\\Users\\me\\document.pdf"
}
```

**Response:**
```json
{
  "ok": true,
  "path": "C:\\Users\\me\\document.pdf"
}
```

---

### `send_file`

Sends a file to a specific peer by virtual IP. Transfers happen in 4096-byte chunks.

**Request:**
```json
{
  "action": "send_file",
  "ip": "10.42.17.6",
  "path": "C:\\Users\\me\\document.pdf"
}
```

**Response:**
```json
{
  "ok": true,
  "ip": "10.42.17.6",
  "path": "C:\\Users\\me\\document.pdf"
}
```

Returns `{ "error": "ip and path required" }` if fields are missing.

---

### `disconnect`

Disconnects a peer by virtual IP. Cleans up connection state, cipher session, and releases the IP.

**Request:**
```json
{
  "action": "disconnect",
  "ip": "10.42.17.6"
}
```

**Response:**
```json
{
  "ok": true,
  "ip": "10.42.17.6"
}
```

Returns `{ "error": "ip required" }` if IP is missing.

---

### `save_config`

Persists the current configuration to disk (`%APPDATA%/P2pVpnDht/config.json`).

**Request:**
```json
{ "action": "save_config" }
```

**Response:**
```json
{ "ok": true }
```

---

### `join_network`

Joins a named network by performing a DHT lookup for the network's target ID. The network is added to the `NetworkStore`.

**Request:**
```json
{
  "action": "join_network",
  "name": "office"
}
```

**Response:**
```json
{
  "ok": true,
  "name": "office"
}
```

Returns `{ "error": "name required" }` if name is empty.

---

### `create_network`

Creates a new network. This adds it to the store and initiates a DHT `FIND_NODE` for the network hash.

**Request:**
```json
{
  "action": "create_network",
  "name": "myteam"
}
```

**Response:**
```json
{
  "ok": true,
  "name": "myteam",
  "virtualIp": "10.42.17.5"
}
```

---

### `remove_network`

Removes a network from the known networks store.

**Request:**
```json
{
  "action": "remove_network",
  "name": "office"
}
```

**Response:**
```json
{
  "ok": true,
  "name": "office"
}
```

---

## Server-Push Events

These are pushed from the server to all connected WebSocket clients.

### `peer_connected`

Emitted when a new peer connects and completes its handshake.

```json
{
  "event": "peer_connected",
  "data": {
    "nodeId": "a1b2c3d4e5f67890",
    "virtualIp": "10.42.17.6",
    "endpoint": "192.168.1.50:9876"
  },
  "timestamp": "2025-01-01T12:00:00Z"
}
```

### `peer_disconnected`

Emitted when a peer is removed (stale or manually disconnected).

```json
{
  "event": "peer_disconnected",
  "data": {
    "virtualIp": "10.42.17.6"
  },
  "timestamp": "2025-01-01T12:05:00Z"
}
```

### `stats_update`

Emitted every 5 seconds with current tunnel statistics.

```json
{
  "event": "stats_update",
  "data": {
    "bytesSent": 1048576,
    "bytesReceived": 2097152,
    "packetsSent": 5000,
    "packetsReceived": 4500,
    "handshakeCount": 3,
    "uptime": 3600,
    "externalEndpoint": "203.0.113.50:9876"
  },
  "timestamp": "2025-01-01T12:00:00Z"
}
```

---

## HTTP API

All HTTP endpoints return JSON with `Content-Type: application/json` and `Access-Control-Allow-Origin: *`.

### `GET /api/status`

Returns the same payload as the `get_status` WebSocket action.

### `GET /api/peers`

Returns the same payload as the `get_peers` WebSocket action.

### `GET /api/config`

Returns the same payload as the `get_config` WebSocket action.

### `GET /api/dht`

Returns the same payload as the `get_dht` WebSocket action.

### `GET /api/stats`

Returns the same payload as the `get_stats` WebSocket action.

### `GET /api/networks`

Returns the same payload as the `get_networks` WebSocket action.

### Static Files

All non-`/api/` GET requests are served from the `wwwroot/` directory. The React UI's `index.html` is served as the fallback for any unmatched path (SPA routing).

## Error Handling

All errors are returned as:

```json
{ "error": "<description>" }
```

Common error messages:
- `"unknown action: <name>"` — unrecognized WebSocket action
- `"no text"` — chat message with empty text
- `"ip required"` — disconnect action without IP
- `"ip and path required"` — send_file without IP or path
- `"name required"` — network action without name
- `"not found"` — unknown HTTP API path
