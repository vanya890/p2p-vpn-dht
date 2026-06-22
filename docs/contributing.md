# Contributing Guide

## Project Structure

```
P2pVpnDht/
├── Program.cs                  # Entry point, CLI argument parsing, GUI bootstrap
├── P2pVpnDht.csproj            # .NET 8.0 WinExe, targets win-x64
├── Core/
│   ├── Node.cs                 # Central orchestrator — owns all subsystems
│   ├── Config.cs               # Configuration record (immutable)
│   ├── PersistentConfig.cs     # JSON load/save to %APPDATA%/P2pVpnDht/config.json
│   ├── Constants.cs            # All protocol and system constants
│   ├── NetworkStore.cs         # Persistent known-networks list
│   ├── NetworkName.cs          # Network name → IP subnet derivation
│   └── PeerConnection.cs       # Per-peer connection state
├── Dht/
│   ├── KademliaEngine.cs       # Kademlia DHT protocol implementation
│   ├── RoutingTable.cs         # 256-bucket XOR routing table
│   ├── KBucket.cs              # Individual k-bucket with LRU eviction
│   ├── Distance.cs             # XOR distance metric and comparisons
│   └── NodeRecord.cs           # DHT node record (NodeId, Endpoint, timestamps)
├── Crypto/
│   ├── KeyPair.cs              # ECDH P-256 key pair generation
│   ├── NoiseHandshake.cs       # ECDH key exchange handshake
│   └── CipherSession.cs        # AES-256-GCM encryption with replay protection
├── Transport/
│   ├── UdpTransport.cs         # Async UDP socket wrapper
│   ├── NatTraversal.cs         # STUN client + hole punching
│   └── LanDiscovery.cs         # LAN broadcast peer discovery
├── Tun/
│   ├── WintunAdapter.cs        # Wintun TUN adapter (P/Invoke) + FallbackTunAdapter
│   └── IpPool.cs               # Virtual IP address pool
├── Pex/
│   └── PexManager.cs           # Peer exchange protocol
├── Features/
│   ├── ChatService.cs          # In-band text chat
│   └── FileShareService.cs     # Chunk-based file transfer
├── Bridge/
│   └── UiBridge.cs             # WebSocket + HTTP bridge for React UI
├── Gui/
│   └── MainForm.cs             # WebView2-based Windows Forms GUI
├── Logging/
│   └── FileLoggerProvider.cs   # Rotating file logger
└── SystemTray/
    └── TrayIcon.cs             # Windows system tray icon

ui/
├── src/
│   ├── App.tsx                 # Root React component
│   ├── main.tsx                # React entry point
│   ├── types/index.ts          # TypeScript interfaces
│   ├── hooks/
│   │   ├── useBackend.ts       # WebSocket connection + action dispatch
│   │   └── useAppState.ts      # Application state management
│   ├── components/
│   │   ├── Sidebar.tsx         # Navigation sidebar
│   │   ├── PeerTable.tsx       # Connected peers list
│   │   ├── DHTPanel.tsx        # DHT routing table view
│   │   ├── LogPanel.tsx        # Activity log
│   │   ├── SettingsPanel.tsx   # Configuration panel
│   │   ├── NetworkModal.tsx    # Network creation/join dialog
│   │   ├── NetworkHeader.tsx   # Network status header
│   │   ├── StatsBar.tsx        # Statistics bar
│   │   └── Titlebar.tsx        # Custom window title bar
│   └── data/mockData.ts        # Fallback mock data
├── package.json                # React + Vite + TailwindCSS
├── vite.config.ts
├── tailwind.config.js
└── tsconfig.json

tests/
└── P2PVPN.Tests/
    ├── CoreTests.cs            # Unit tests for crypto, DHT, IP pool, config
    └── IntegrationTests.cs     # Integration test suite
```

## Prerequisites

- **.NET 8.0 SDK** — `dotnet --version` should show 8.x
- **Node.js 18+** — for building the React UI
- **Windows** — the project targets `win-x64` and uses Windows Forms + Wintun
- **WebView2 Runtime** — installed on Windows 10/11 by default

## Building

### Backend

```bash
# Restore and build
dotnet build -c Release

# Publish self-contained
dotnet publish -c Release -r win-x64 --self-contained -o ./publish
```

### Frontend

```bash
cd ui
npm install
npm run build
```

The Vite build outputs to `ui/dist/`, which is automatically copied to the backend's `wwwroot/` directory during the .NET build (configured in the `.csproj`).

### Full Build

```bash
dotnet build -c Release
```

This will:
1. Build the React UI (if `ui/node_modules` exists)
2. Copy `ui/dist/` to the output `wwwroot/`
3. Compile the .NET backend

## Running Tests

```bash
dotnet test
```

Tests use xUnit and cover:
- `KeyPairTests` — key generation, round-trip, uniqueness
- `CipherSessionTests` — encrypt/decrypt, replay detection, key derivation
- `NoiseHandshakeTests` — full handshake, session creation from shared secret
- `DistanceTests` — XOR metric, comparison, bucket indexing
- `KBucketTests` — add/update, LRU eviction, find
- `RoutingTableTests` — bucket distribution, nearest-node lookup
- `IpPoolTests` — IP assignment, subnet validation, release, reverse lookup
- `NetworkNameTests` — IP formatting, subnet consistency
- `NodeRecordTests` — alive detection
- `ConfigTests` — default values
- `PeerConnectionTests` — state creation

## Code Style

### C# (Backend)

- Target framework: `net8.0-windows`
- Nullable reference types: enabled
- Implicit usings: enabled
- Records for immutable data (`Config`, `NodeRecord`, `KeyPair`, `ChatMessage`)
- `sealed class` for mutable singletons (`Node`, `KademliaEngine`, `UiBridge`)
- Thread safety: `lock` statements on dedicated lock objects, `Interlocked` for counters
- No third-party dependencies beyond `Microsoft.Extensions.Logging`, `Microsoft.Web.WebView2`, and `TunnelForge.WinTun`
- XML doc comments on public APIs

### TypeScript (Frontend)

- React 18 with hooks (functional components only)
- Vite for build tooling
- TailwindCSS for styling
- `camelCase` for variable/function names matching the JSON API
- No state management library — React state + custom hooks

## Architecture Decisions

### Why UDP?

A single UDP socket handles all message types. This simplifies NAT traversal (one port to hole-punch) and avoids head-of-line blocking. The tradeoff is manual reliability — DHT requests use `TaskCompletionSource` with timeouts instead of TCP retransmission.

### Why Wintun?

Wintun is a lightweight TUN driver for Windows that doesn't require a TAP-Windows installation. It's used by WireGuard and has excellent performance. `FallbackTunAdapter` provides a loopback-only mode for testing without admin privileges.

### Why ECDH P-256 + AES-256-GCM?

P-256 is widely supported, fast on modern CPUs (via AES-NI), and provides 128-bit security. AES-GCM provides authenticated encryption with a single operation. The HKDF derivation produces independent send/recv keys from the shared secret.

### Why Kademlia?

Kademlia's XOR metric provides efficient O(log n) lookups. The 256-bucket routing table with k=20 provides good diversity. PEX accelerates discovery beyond what DHT alone provides.

### Network Isolation via Name Hash

Using `SHA-256(networkName)` to derive the subnet ensures that different network names produce different subnets without coordination. Two nodes using the same network name will automatically get IPs in the same /24 subnet.

### UI Architecture

The React UI communicates exclusively via WebSocket. The `UiBridge` pushes events (peer changes, stats) every 5 seconds or on state changes. The WebView2 control hosts the UI inside a Windows Forms window, with a fallback label if WebView2 is unavailable.

## Adding New Message Types

1. Define the type byte constant in `Core/Constants.cs`
2. Add a case to `Node.OnMessageReceived` for dispatching
3. Implement the handler method in the appropriate service class
4. If the service doesn't exist, create it in `Features/`
5. Update the protocol documentation in `docs/protocol.md`

## Adding New WebSocket Actions

1. Add the action name to the `switch` in `UiBridge.ProcessMessage`
2. Implement the handler method (e.g., `HandleNewAction`)
3. If the action returns data, add a corresponding HTTP endpoint in `HandleHttpAsync`
4. Update the API documentation in `docs/api.md`

## Configuration

The `Config` record (`Core/Config.cs`) is the source of truth for all settings. To add a new configuration option:

1. Add the property to the `Config` record with a default value
2. Add serialization support to `PersistentConfig.SavedConfig` if it should be persisted
3. Reference the value via `_config.PropertyName` in the appropriate service
4. Do not hardcode values — always use `Config` references
