import { Network, Peer, DHTNode, TunnelStats, AppSettings, LogEntry } from '../types';

const DHT_BOOTSTRAP = [
  'bootstrap1.p2pvpn.net:6881',
  'bootstrap2.p2pvpn.net:6881',
  'router.bittorrent.com:6881',
];

const generateId = () => Math.random().toString(36).slice(2, 18).toUpperCase();

const MOCK_PEERS_HOME: Peer[] = [
  { id: generateId(), name: 'DESKTOP-A1B2C3', virtualIp: '26.100.0.2', realIp: '95.141.32.11', port: 6881, status: 'connected', latency: 12, os: 'Windows 11', lastSeen: new Date(), isOwner: false },
  { id: generateId(), name: 'LAPTOP-X9Y8Z7', virtualIp: '26.100.0.3', realIp: '178.220.14.55', port: 6881, status: 'connected', latency: 34, os: 'Windows 10', lastSeen: new Date(), isOwner: false },
  { id: generateId(), name: 'PC-GAMING-RIG', virtualIp: '26.100.0.4', realIp: '91.205.77.3', port: 6881, status: 'connecting', latency: undefined, os: 'Windows 11', lastSeen: new Date(Date.now() - 15000), isOwner: false },
];

const MOCK_PEERS_OFFICE: Peer[] = [
  { id: generateId(), name: 'WORKSTATION-01', virtualIp: '26.200.0.2', realIp: '212.44.108.90', port: 6881, status: 'connected', latency: 8, os: 'Windows Server 2022', lastSeen: new Date(), isOwner: false },
  { id: generateId(), name: 'WORKSTATION-02', virtualIp: '26.200.0.3', realIp: '212.44.108.91', port: 6881, status: 'disconnected', os: 'Windows 10', lastSeen: new Date(Date.now() - 300000), isOwner: false },
];

export const MOCK_NETWORKS: Network[] = [
  { id: generateId(), name: 'Home Network', description: 'Personal home network for gaming and file sharing', virtualSubnet: '26.100.0.0/24', myVirtualIp: '26.100.0.1', status: 'online', peers: MOCK_PEERS_HOME, createdAt: new Date(Date.now() - 86400000 * 30), isOwner: true, memberCount: 4, maxMembers: 100, encryption: 'AES-256', dhtBootstrap: DHT_BOOTSTRAP },
  { id: generateId(), name: 'Office VPN', description: 'Secure office network tunnel', virtualSubnet: '26.200.0.0/24', myVirtualIp: '26.200.0.5', status: 'online', peers: MOCK_PEERS_OFFICE, createdAt: new Date(Date.now() - 86400000 * 7), isOwner: false, memberCount: 3, maxMembers: 50, encryption: 'ChaCha20', dhtBootstrap: DHT_BOOTSTRAP },
];

export const MOCK_DHT_NODES: DHTNode[] = [
  { nodeId: 'A' + generateId(), ip: '95.141.32.11', port: 6881, lastSeen: new Date() },
  { nodeId: 'B' + generateId(), ip: '178.220.14.55', port: 6881, lastSeen: new Date() },
  { nodeId: 'C' + generateId(), ip: '91.205.77.3', port: 6882, lastSeen: new Date(Date.now() - 5000) },
  { nodeId: 'D' + generateId(), ip: '212.44.108.90', port: 6881, lastSeen: new Date(Date.now() - 2000) },
  { nodeId: 'E' + generateId(), ip: '5.61.240.10', port: 6881, lastSeen: new Date(Date.now() - 8000) },
  { nodeId: 'F' + generateId(), ip: '109.234.158.2', port: 6883, lastSeen: new Date() },
];

export const MOCK_STATS: TunnelStats = { bytesSent: 104857600, bytesReceived: 52428800, packetsSent: 12400, packetsReceived: 11200, uptime: 3600 * 5 + 42 * 60 + 17 };

export const DEFAULT_SETTINGS: AppSettings = {
  username: 'USER-' + generateId().slice(0, 6),
  avatarColor: '#5865f2',
  autoConnect: true, startWithWindows: true, minimizeToTray: true, showNotifications: true,
  encryption: 'AES-256', dhtPort: 6881, vpnPort: 27015,
  dhtBootstrapNodes: DHT_BOOTSTRAP, tapAdapterName: 'p2pvpn-tap0', logLevel: 'info',
};

export const MOCK_LOGS: LogEntry[] = [
  { id: '1', timestamp: new Date(Date.now() - 3000), level: 'info', message: 'DHT bootstrap completed. 6 nodes discovered.', source: 'DHT' },
  { id: '2', timestamp: new Date(Date.now() - 2800), level: 'info', message: 'PEX handshake with DESKTOP-A1B2C3 successful', source: 'PEX' },
  { id: '3', timestamp: new Date(Date.now() - 2500), level: 'info', message: 'Tunnel established: 26.100.0.1 <-> 26.100.0.2 (AES-256)', source: 'TUNNEL' },
  { id: '4', timestamp: new Date(Date.now() - 2000), level: 'info', message: 'Tunnel established: 26.100.0.1 <-> 26.100.0.3 (AES-256)', source: 'TUNNEL' },
  { id: '5', timestamp: new Date(Date.now() - 1500), level: 'warn', message: 'PC-GAMING-RIG NAT traversal failed, retrying...', source: 'NAT' },
  { id: '6', timestamp: new Date(Date.now() - 1000), level: 'info', message: 'DHT peer announcement broadcast sent', source: 'DHT' },
  { id: '7', timestamp: new Date(Date.now() - 500), level: 'debug', message: 'Keepalive sent to 2 peers', source: 'TUNNEL' },
  { id: '8', timestamp: new Date(), level: 'info', message: 'Routing table updated: 3 active routes', source: 'TAP' },
];