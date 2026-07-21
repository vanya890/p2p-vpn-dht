export type PeerStatus = 'connected' | 'connecting' | 'disconnected' | 'error';
export type NetworkStatus = 'online' | 'offline' | 'degraded';

export interface Peer {
  id: string;
  name: string;
  virtualIp: string;
  realIp?: string;
  port?: number;
  status: PeerStatus;
  latency?: number;
  os?: string;
  lastSeen?: Date;
  isOwner?: boolean;
  packetLoss?: number;
  jitter?: number;
}

export interface Network {
  id: string;
  name: string;
  description?: string;
  password?: string;
  virtualSubnet: string;
  myVirtualIp: string;
  status: NetworkStatus;
  peers: Peer[];
  createdAt: Date;
  isOwner: boolean;
  memberCount: number;
  maxMembers: number;
  encryption: 'AES-256' | 'ChaCha20';
  dhtBootstrap: string[];
}

export interface DHTNode {
  nodeId: string;
  ip: string;
  port: number;
  lastSeen: Date;
}

export interface TunnelStats {
  bytesSent: number;
  bytesReceived: number;
  packetsSent: number;
  packetsReceived: number;
  uptime: number;
  nodeId?: string;
  virtualIp?: string;
}

export interface AppSettings {
  username: string;
  autoConnect: boolean;
  startWithWindows: boolean;
  minimizeToTray: boolean;
  showNotifications: boolean;
  encryption: 'AES-256' | 'ChaCha20';
  dhtPort: number;
  vpnPort: number;
  dhtBootstrapNodes: string[];
  tapAdapterName: string;
  logLevel: 'debug' | 'info' | 'warn' | 'error';
  avatarColor: string;
}

export interface LogEntry {
  id: string;
  timestamp: Date;
  level: 'debug' | 'info' | 'warn' | 'error';
  message: string;
  source?: string;
}

export interface Channel {
  id: string;
  name: string;
  network: string;
  createdAt: Date;
  isDefault?: boolean;
}

export interface ChannelMessage {
  id: string;
  channel: string;
  sender: string;
  senderName?: string;
  text: string;
  timestamp: Date;
  isDM?: boolean;
}

export interface DMConversation {
  peerId: string;
  peerName: string;
  virtualIp: string;
  lastMessage?: string;
  lastTimestamp?: Date;
  unreadCount: number;
}

export interface Friend {
  peerId: string;
  peerName: string;
  virtualIp: string;
  addedAt: Date;
}

export interface DHTDetail {
  nodeId: string;
  virtualIp: string;
  network?: string;
  peerCount: number;
  dhtCount: number;
  uptime: number;
  bytesSent: number;
  bytesReceived: number;
}