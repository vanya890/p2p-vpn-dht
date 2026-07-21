import { useState, useCallback, useRef, useEffect } from 'react';
import type { Peer, LogEntry, DHTNode, Channel, ChannelMessage, DMConversation, Friend, DHTDetail, AppSettings } from '../../../types';

export interface BackendPeer {
  nodeId: string;
  virtualIp: string;
  endpoint: string;
  isAlive: boolean;
  connectedAt: string;
  latencyMs: number;
  jitterMs: number;
  packetLoss: number;
}

export interface BackendDhtNode {
  nodeId: string;
  endpoint: string;
  isAlive: boolean;
  lastSeen: string;
}

interface BackendStatus {
  nodeId: string;
  virtualIp: string;
  network: string;
  peerCount: number;
  dhtCount: number;
  udpPort: number;
}

interface BackendStats {
  bytesSent: number;
  bytesReceived: number;
  packetsSent: number;
  packetsReceived: number;
  handshakeCount: number;
  uptime: number;
  externalEndpoint?: string;
}

export interface BackendState {
  connected: boolean;
  reconnectAttempt: number;
  status: BackendStatus | null;
  peers: BackendPeer[];
  dhtNodes: BackendDhtNode[];
  stats: BackendStats | null;
  knownNetworks: string[];
  logs: LogEntry[];
  channels: Channel[];
  messages: ChannelMessage[];
  dmConversations: DMConversation[];
  friends: Friend[];
  dhtDetail: DHTDetail | null;
  typingUsers: string[];
  unreadCounts: Record<string, number>;
  settings: AppSettings | null;
  inviteCode: string | null;
  transfers: Array<{ id: string; fileName: string; fileSize: number; bytesTransferred: number; progress: number; status: string; targetIp: string }>;
  ws: WebSocket | null;
}

export function useBackendState() {
  const wsRef = useRef<WebSocket | null>(null);
  const [state, setState] = useState<BackendState>({
    connected: false,
    reconnectAttempt: 0,
    status: null,
    peers: [],
    dhtNodes: [],
    stats: null,
    knownNetworks: [],
    logs: [],
    channels: [],
    messages: [],
    dmConversations: [],
    friends: [],
    dhtDetail: null,
    typingUsers: [],
    unreadCounts: {},
    settings: null,
    inviteCode: null,
    transfers: [],
    ws: null,
  });

  const logIdRef = useRef(100);
  const msgIdRef = useRef(100);
  const typingTimeoutsRef = useRef<Map<string, number>>(new Map());
  const pendingMessagesRef = useRef<Array<{ action: string; data?: Record<string, unknown> }>>([]);

  const addLog = useCallback((level: LogEntry['level'], message: string, source?: string) => {
    setState(prev => ({
      ...prev,
      logs: [{
        id: String(logIdRef.current++),
        timestamp: new Date(),
        level,
        message,
        source
      }, ...prev.logs].slice(0, 200),
    }));
  }, []);

  const sendAction = useCallback((action: string, data?: Record<string, unknown>) => {
    if (wsRef.current?.readyState === WebSocket.OPEN) {
      wsRef.current.send(JSON.stringify({ action, ...data }));
    } else {
      pendingMessagesRef.current.push({ action, data });
    }
  }, []);

  const flushPending = useCallback(() => {
    if (wsRef.current?.readyState !== WebSocket.OPEN) return;
    while (pendingMessagesRef.current.length > 0) {
      const msg = pendingMessagesRef.current.shift()!;
      wsRef.current.send(JSON.stringify({ action: msg.action, ...msg.data }));
    }
  }, []);

  const refreshPeers = useCallback(() => {
    sendAction('get_peers');
    sendAction('get_status');
  }, [sendAction]);

  const refreshAll = useCallback(() => {
    sendAction('get_status');
    sendAction('get_peers');
    sendAction('get_dht');
    sendAction('get_stats');
  }, [sendAction]);

  const connectToPeer = useCallback((address: string) => {
    sendAction('connect', { address });
    addLog('info', `Connecting to ${address}...`, 'DHT');
  }, [sendAction, addLog]);

  const pingPeer = useCallback((ip: string) => {
    sendAction('ping', { ip });
  }, [sendAction]);

  const joinNetworkByName = useCallback((name: string) => {
    sendAction('join_network', { name });
    addLog('info', `Joining network: ${name}`, 'DHT');
  }, [sendAction, addLog]);

  const createNetworkBackend = useCallback((name: string) => {
    sendAction('create_network', { name });
    addLog('info', `Creating network: ${name}`, 'DHT');
  }, [sendAction, addLog]);

  const sendChat = useCallback((text: string) => {
    sendAction('chat', { text });
    addLog('info', `Chat: ${text}`, 'CHAT');
  }, [sendAction, addLog]);

  const sendFile = useCallback((ip: string, filePath: string) => {
    sendAction('send_file', { ip, path: filePath });
    addLog('info', `Sending file to ${ip}: ${filePath}`, 'FILE');
  }, [sendAction, addLog]);

  const shareFile = useCallback((filePath: string) => {
    sendAction('share', { path: filePath });
    addLog('info', `Sharing file: ${filePath}`, 'FILE');
  }, [sendAction, addLog]);

  const disconnectPeer = useCallback((ip: string) => {
    sendAction('disconnect', { ip });
    addLog('warn', `Disconnecting peer: ${ip}`, 'VPN');
  }, [sendAction, addLog]);

  const saveConfig = useCallback(() => {
    sendAction('save_config');
    addLog('info', 'Config saved', 'SYSTEM');
  }, [addLog]);

  const removeNetwork = useCallback((name: string) => {
    sendAction('remove_network', { name });
    addLog('warn', `Removed network: ${name}`, 'SYSTEM');
  }, [sendAction, addLog]);

  const getChannels = useCallback(() => {
    sendAction('get_channels');
  }, [sendAction]);

  const createChannel = useCallback((name: string) => {
    sendAction('create_channel', { name });
    addLog('info', `Created channel: #${name}`, 'CHANNEL');
  }, [sendAction, addLog]);

  const deleteChannel = useCallback((name: string) => {
    sendAction('delete_channel', { name });
    addLog('warn', `Deleted channel: #${name}`, 'CHANNEL');
  }, [sendAction, addLog]);

  const getMessages = useCallback((channel: string) => {
    sendAction('get_messages', { channel });
  }, [sendAction]);

  const sendMessage = useCallback((channel: string, text: string) => {
    sendAction('send_message', { channel, text });
  }, [sendAction]);

  const sendDM = useCallback((peerId: string, text: string) => {
    sendAction('send_dm', { peerId, text });
  }, [sendAction]);

  const getDM = useCallback((peerId: string) => {
    sendAction('get_dm', { peerId });
  }, [sendAction]);

  const getDMConversations = useCallback(() => {
    sendAction('get_dm_conversations');
  }, [sendAction]);

  const getSettings = useCallback(() => {
    sendAction('get_settings');
  }, [sendAction]);

  const updateSettings = useCallback((partial: Partial<AppSettings>) => {
    sendAction('update_settings', partial as Record<string, unknown>);
    addLog('info', 'Settings updated', 'CONFIG');
  }, [sendAction, addLog]);

  const getDHTDetail = useCallback(() => {
    sendAction('get_dht_detail');
  }, [sendAction]);

  const addFriend = useCallback((peerId: string) => {
    sendAction('add_friend', { nodeId: peerId });
    addLog('info', `Added friend: ${peerId}`, 'SOCIAL');
  }, [sendAction, addLog]);

  const removeFriend = useCallback((peerId: string) => {
    sendAction('remove_friend', { nodeId: peerId });
    addLog('info', `Removed friend: ${peerId}`, 'SOCIAL');
  }, [sendAction, addLog]);

  const getFriends = useCallback(() => {
    sendAction('get_contacts');
  }, [sendAction]);

  const generateInvite = useCallback(() => {
    sendAction('generate_invite');
  }, [sendAction]);

  const importInvite = useCallback((code: string) => {
    sendAction('import_invite', { code });
    addLog('info', `Importing invite: ${code}`, 'SYSTEM');
  }, [sendAction, addLog]);

  const getTransfers = useCallback(() => {
    sendAction('get_transfers');
  }, [sendAction]);

  const sendTyping = useCallback((channel: string) => {
    sendAction('typing', { channel });
  }, [sendAction]);

  const debouncedSendTypingRef = useRef<number | undefined>(undefined);

  const sendTypingDebounced = useCallback((channel: string) => {
    if (debouncedSendTypingRef.current) {
      clearTimeout(debouncedSendTypingRef.current);
    }
    debouncedSendTypingRef.current = window.setTimeout(() => {
      sendAction('typing', { channel });
    }, 500);
  }, [sendAction]);

  const markRead = useCallback((channelId?: string, dmWith?: string) => {
    sendAction('mark_read', { channelId, dmWith });
    if (channelId) setState(prev => ({ ...prev, unreadCounts: { ...prev.unreadCounts }, [channelId]: undefined }));
    if (dmWith) setState(prev => ({ ...prev, unreadCounts: { ...prev.unreadCounts }, [`dm_${dmWith}`]: undefined }));
  }, [sendAction]);

  return {
    state,
    addLog,
    sendAction,
    flushPending,
    refreshPeers,
    refreshAll,
    connectToPeer,
    pingPeer,
    joinNetworkByName,
    createNetworkBackend,
    sendChat,
    sendFile,
    shareFile,
    disconnectPeer,
    saveConfig,
    removeNetwork,
    getChannels,
    createChannel,
    deleteChannel,
    getMessages,
    sendMessage,
    sendDM,
    getDM,
    getDMConversations,
    getSettings,
    updateSettings,
    getDHTDetail,
    addFriend,
    removeFriend,
    getFriends,
    generateInvite,
    importInvite,
    getTransfers,
    sendTyping,
    sendTypingDebounced,
    markRead,
  };
}
