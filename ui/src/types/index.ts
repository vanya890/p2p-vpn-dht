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
  jitterMs?: number;
  os?: string;
  lastSeen?: Date;
  isOwner?: boolean;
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
  isDefault?: boolean;
}

export interface DHTNode {
  nodeId: string;
  ip: string;
  port: number;
  lastSeen: Date;
  isAlive?: boolean;
}

export interface TunnelStats {
  bytesSent: number;
  bytesReceived: number;
  packetsSent: number;
  packetsReceived: number;
  uptime: number;
}

export interface AppSettings {
  username: string;
  avatarColor: string;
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
  unreadCounts?: Record<string, number>;
}

export interface LogEntry {
  id: string;
  timestamp: Date;
  level: 'debug' | 'info' | 'warn' | 'error';
  message: string;
  source?: string;
}

export interface ChannelMessage {
  id: string;
  channelId: string;
  senderId: string;
  senderName: string;
  text: string;
  timestamp: Date;
  isDM?: boolean;
}

export interface Channel {
  id: string;
  networkId: string;
  name: string;
  description?: string;
  type: 'text' | 'voice';
  createdAt: Date;
  isDefault?: boolean;
}

export interface DMConversation {
  id: string;
  peerId: string;
  peerName: string;
  peerIp: string;
  lastMessage?: string;
  lastMessageTime?: Date;
  unreadCount?: number;
}

export interface Friend {
  id: string;
  peerId: string;
  peerName: string;
  virtualIp: string;
  displayName: string;
  isOnline?: boolean;
  lastSeen?: Date;
}

export interface DHTDetail {
  nodeId: string;
  virtualIp: string;
  network: string;
  peerCount: number;
  dhtCount: number;
  uptime: number;
  bytesSent: number;
  bytesReceived: number;
}