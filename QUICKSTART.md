# Quick Start Guide

## Installation

### Prerequisites
- Windows 10 or later
- .NET 8.0 Runtime or SDK
- Administrator privileges (for network adapter)

### Download & Setup

1. Clone the repository:
```bash
git clone https://github.com/vanya890/p2p-vpn-dht.git
cd p2p-vpn-dht
```

2. Build the project:
```bash
dotnet build -c Release
```

3. Run the application:
```bash
cd src/P2PVPN.UI
dotnet run -c Release
```

## Usage

### Starting the VPN

1. Launch P2P VPN application
2. The application automatically initializes the DHT network
3. Your local Node ID is displayed in the header
4. Status indicator shows connection state

### Connecting to Peers

1. Wait for the DHT to discover peers
2. Connected peers appear in the "Connected Peers" list
3. Real-time statistics show network activity
4. Click "Refresh Network Stats" to update

### Network Status

- **Status Indicator**: Green = Connected, Red = Disconnected
- **Connected Peers**: Number of active peer connections
- **Node ID**: Unique identifier for this node
- **Peer Details**: Address, connection status, last seen time

## Configuration

Edit `src/P2PVPN.UI/App.xaml.cs` to modify:

```csharp
// Network configuration
var dhtNode = new KademliaDhtNode(logger, k: 20, alpha: 3);
var p2pNetwork = new P2PNetworkNode(logger, listenPort: 0);
```

## Troubleshooting

### Application won't start
- Ensure .NET 8.0 is installed: `dotnet --version`
- Try building in Debug mode: `dotnet build`

### No peers connecting
- Check network connection
- Verify firewall isn't blocking UDP
- Check console logs for errors

### Low peer count
- Wait for DHT initialization (1-2 minutes)
- Check if peers are online
- Verify network connectivity

## Development

See [CONTRIBUTING.md](CONTRIBUTING.md) for development setup.

## Support

For issues, open a GitHub issue with:
- Error message
- Log output
- Windows version
- .NET version

## License

MIT
