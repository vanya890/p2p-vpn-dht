import { useState, useEffect, useCallback, useRef } from 'react';
import { Peer, LogEntry, TunnelStats, DHTNode, Channel, ChannelMessage, DMConversation, Friend, DHTDetail, AppSettings } from '../types';

const WS_URL = 'ws://127.0.0.1:8765';

interface BackendStatus {
  nodeId: string;
  virtualIp: string;
  network: string;
  peerCount: number;
  dhtCount: number;
  udpPort: number;
}

interface BackendPeer {
  nodeId: string;
  virtualIp: string;
  endpoint: string;
  isAlive: boolean;
  connectedAt: string;
  latencyMs: number;
  jitterMs: number;
  packetLoss: number;
}

interface BackendDhtNode {
  nodeId: string;
  endpoint: string;
  isAlive: boolean;
  lastSeen: string;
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

export function useBackend() {
  const [connected, setConnected] = useState(false);
  const [reconnectAttempt, setReconnectAttempt] = useState(0);
  const [status, setStatus] = useState<BackendStatus | null>(null);
  const [peers, setPeers] = useState<BackendPeer[]>([]);
  const [dhtNodes, setDhtNodes] = useState<BackendDhtNode[]>([]);
  const [stats, setStats] = useState<BackendStats | null>(null);
  const [knownNetworks, setKnownNetworks] = useState<string[]>([]);
  const [logs, setLogs] = useState<LogEntry[]>([]);
  const [channels, setChannels] = useState<Channel[]>([]);
  const [messages, setMessages] = useState<ChannelMessage[]>([]);
  const [dmConversations, setDmConversations] = useState<DMConversation[]>([]);
  const [friends, setFriends] = useState<Friend[]>([]);
  const [dhtDetail, setDhtDetail] = useState<DHTDetail | null>(null);
  const [typingUsers, setTypingUsers] = useState<string[]>([]);
  const [unreadCounts, setUnreadCounts] = useState<Record<string, number>>({});
  const [settings, setSettings] = useState<AppSettings | null>(null);
  const [inviteCode, setInviteCode] = useState<string | null>(null);
  const [transfers, setTransfers] = useState<Array<{id: string; fileName: string; fileSize: number; bytesTransferred: number; progress: number; status: string; targetIp: string}>>([]);
  
  const [channelCursors, setChannelCursors] = useState<Record<string, {first: string|null; last: string|null}>>({});
  const [channelHasMorePrev, setChannelHasMorePrev] = useState<Record<string, boolean>>({});
  const [channelHasMoreNext, setChannelHasMoreNext] = useState<Record<string, boolean>>({});
  const wsRef = useRef<WebSocket | null>(null);
  const reconnectTimer = useRef<number | undefined>(undefined);
  const logIdRef = useRef(100);
  const pendingMessagesRef = useRef<Array<{ action: string; data?: Record<string, unknown> }>>([]);
  const msgIdRef = useRef(100);
  const logsRef = useRef<Map<string, LogEntry>>(new Map());

  const addLog = useCallback((level: LogEntry['level'], message: string, source?: string) => {
    const id = String(logIdRef.current++);
    const entry: LogEntry = {
      id,
      timestamp: new Date(),
      level,
      message,
      source
    };
    logsRef.current.set(id, entry);
    
    setLogs(prev => {
      const newLogs = [entry, ...Array.from(prev.values()).slice(0, 199)];
      return newLogs;
    });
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

  const connect = useCallback(() => {
    if (wsRef.current?.readyState === WebSocket.OPEN) return;

    try {
      const ws = new WebSocket(WS_URL);
      wsRef.current = ws;

      ws.onopen = () => {
        setConnected(true);
        setReconnectAttempt(0);
        addLog('info', 'Connected to P2P VPN backend', 'BRIDGE');
        sendAction('get_status');
        flushPending();
        sendAction('get_peers');
        sendAction('get_dht');
        sendAction('get_stats');
        sendAction('get_networks');
        sendAction('get_channels');
        sendAction('get_settings');
        sendAction('get_dm_conversations');
        sendAction('get_contacts');
        sendAction('get_dht_detail');
        sendAction('get_invite_code');
      };

      ws.onmessage = (event) => {
        try {
          const data = JSON.parse(event.data);

          if (data.event === 'peer_connected') {
            addLog('info', `Peer connected: ${data.data.virtualIp} (${data.data.nodeId})`, 'VPN');
            refreshPeers();
          } else if (data.event === 'peer_disconnected') {
            addLog('warn', `Peer disconnected: ${data.data.virtualIp}`, 'VPN');
            refreshPeers();
          } else if (data.event === 'stats_update') {
            setStats(data.data);
          } else if (data.event === 'chat_message') {
            addLog('info', `[Chat] ${data.data.sender}: ${data.data.text}`, 'CHAT');
          } else if (data.event === 'dm_message') {
            const msg: ChannelMessage = {
              id: data.data.id || String(msgIdRef.current++),
              channel: `dm-${data.data.sender}`,
              sender: data.data.sender,
              senderName: data.data.senderName || data.data.sender,
              text: data.data.text,
              timestamp: new Date(data.data.timestamp || Date.now()),
              isDM: true,
            };
            setMessages(prev => {
              if (prev.some(m => m.id === msg.id)) return prev;
              return [...prev, msg];
            });
          } else if (data.event === 'channel_message') {
            const msg: ChannelMessage = {
              id: data.data.id || String(msgIdRef.current++),
              channel: data.data.channel,
              sender: data.data.sender,
              senderName: data.data.senderName || data.data.sender,
              text: data.data.text,
              timestamp: new Date(data.data.timestamp || Date.now()),
            };
            setMessages(prev => {
              if (prev.some(m => m.id === msg.id)) return prev;
              return [...prev, msg];
            });
          } else if (data.event === 'channel_created') {
            const ch: Channel = {
              id: data.data.id || data.data.name,
              name: data.data.name,
              network: data.data.network || '',
              createdAt: new Date(data.data.timestamp || Date.now()),
            };
            setChannels(prev => [...prev, ch]);
          } else if (data.event === 'channel_deleted') {
            setChannels(prev => prev.filter(c => c.name !== data.data.name));
          } else if (data.event === 'file_announced') {
            addLog('info', `[File] ${data.data.sender} sharing: ${data.data.fileName}`, 'FILE');
          } else if (data.event === 'typing') {
            const userName = data.data.senderName || data.data.sender;
            setTypingUsers(prev => {
              if (prev.includes(userName)) return prev;
              setTimeout(() => setTypingUsers(p => p.filter(u => u !== userName)), 3000);
              return [...prev, userName];
            });
          } else if (data.event === 'friend_added') {
            setFriends(prev => [...prev, {
              peerId: data.data.peerId,
              peerName: data.data.peerName,
              virtualIp: data.data.virtualIp,
              addedAt: new Date(),
            }]);
          } else if (data.event === 'friend_removed') {
            setFriends(prev => prev.filter(f => f.peerId !== data.data.peerId));
          } else if (data.settings !== undefined) {
            setSettings(data.settings);
          } else if (data.channels !== undefined && Array.isArray(data.channels)) {
            setChannels(data.channels.map((c: Channel, i: number) => ({
              id: c.id || c.name || String(i),
              name: c.name,
              network: c.network || '',
              createdAt: c.createdAt ? new Date(c.createdAt) : new Date(),
              isDefault: c.isDefault,
            })));
          } else if (data.messages !== undefined && Array.isArray(data.messages)) {
            const channel = data.messages[0]?.channel || 'general';
            setMessages(prev => {
              const existingIds = new Set(prev.map(m => m.id));
              const newMessages = data.messages
                .map((m: ChannelMessage, i: number) => ({
                  id: m.id || String(msgIdRef.current++),
                  channel: m.channel,
                  sender: m.sender,
                  senderName: m.senderName || m.sender,
                  text: m.text,
                  timestamp: m.timestamp ? new Date(m.timestamp) : new Date(),
                  isDM: m.isDM,
                }))
                .filter(m => !existingIds.has(m.id));
              
              if (newMessages.length === 0) return prev;
              return [...prev, ...newMessages];
            });
            
            if (data.pagination) {
              setChannelCursors(prev => ({ ...prev, [channel]: {
                first: data.pagination.firstCursor ?? prev[channel]?.first ?? null,
                last: data.pagination.lastCursor ?? prev[channel]?.last ?? null,
              } }));
              setChannelHasMorePrev(prev => ({ ...prev, [channel]: data.pagination.hasPrev ?? false }));
              setChannelHasMoreNext(prev => ({ ...prev, [channel]: data.pagination.hasNext ?? false }));
            }
          }
          } else if (data.networks !== undefined && Array.isArray(data.networks)) {
            setKnownNetworks(data.networks);
          } else if (data.nodeId !== undefined && data.virtualIp !== undefined && data.network !== undefined) {
            setStatus(data);
          } else if (data.dmConversations !== undefined && Array.isArray(data.dmConversations)) {
            setDmConversations(data.dmConversations.map((c: { ip: string; name?: string; peerName?: string; unreadCount?: number }) => ({
              peerId: c.ip,
              peerName: c.peerName || c.name || c.ip,
              virtualIp: c.ip,
              lastMessage: '',
              lastTimestamp: new Date(),
              unreadCount: c.unreadCount || 0,
            })));
          } else if (data.friends !== undefined && Array.isArray(data.friends)) {
            setFriends(data.friends);
          } else if (data.contacts !== undefined && Array.isArray(data.contacts)) {
            setFriends(data.contacts.map((c: { nodeId: string; displayName?: string; virtualIp?: string; isFriend?: boolean }) => ({
              peerId: c.nodeId,
              peerName: c.displayName || c.nodeId.slice(0, 8),
              virtualIp: c.virtualIp || '',
              addedAt: new Date(),
            })).filter((f: { peerId: string }) => f.peerId));
          } else if (data.dhtDetail !== undefined) {
            setDhtDetail(data.dhtDetail);
          } else if (data.code !== undefined && data.network !== undefined && data.endpoint !== undefined) {
            setInviteCode(data.code);
          } else if (data.inviteCode !== undefined) {
            setInviteCode(data.inviteCode);
          } else if (data.unread !== undefined && typeof data.unread === 'object') {
            setUnreadCounts(data.unread);
          } else if (data.transfers !== undefined && Array.isArray(data.transfers)) {
            setTransfers(data.transfers);
          } else if (Array.isArray(data) && data.length > 0 && data[0].endpoint !== undefined) {
            if (data[0].connectedAt !== undefined) {
              setPeers(data);
            } else {
              setDhtNodes(data);
            }
          }
        } catch (err) {
          console.error('WebSocket parsing failed:', err);
        }
      };

      ws.onclose = () => {
        setConnected(false);
        reconnectTimer.current = window.setTimeout(connect, Math.min(3000 * Math.pow(2, reconnectAttempt), 30000));
        setReconnectAttempt(a => a + 1);
        addLog('warn', 'Disconnected from backend, reconnecting...', 'BRIDGE');
      };

      ws.onerror = (err) => {
        addLog('error', 'WebSocket error occurred', 'BRIDGE');
        ws.close();
      };
    } catch {
      reconnectTimer.current = window.setTimeout(connect, 3000);
    }
  }, [addLog, sendAction]);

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

  const createNetwork = useCallback((name: string) => {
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

  const getMessages = useCallback((channel: string, cursor?: string, direction: 'backward'|'forward' = 'backward') => {
    sendAction('get_messages', { channel, cursor, direction });
  }, [sendAction]);

  const sendMessage = useCallback((channel: string, text: string) => {
    sendAction('send_message', { channel, text });
  }, [sendAction]);

  const sendDM = useCallback((peerId: string, text: string) => {
    sendAction('send_dm', { peerId, text });
  }, [sendAction]);

  const getDM = useCallback((peerId: string, cursor?: string, direction: 'backward'|'forward' = 'backward') => {
    sendAction('get_dm', { peerId, cursor, direction });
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

  const markRead = useCallback((channelId?: string, dmWith?: string) => {
    sendAction('mark_read', { channelId, dmWith });
    if (channelId) setUnreadCounts(prev => { const n = { ...prev }; delete n[channelId]; return n; });
    if (dmWith) setUnreadCounts(prev => { const n = { ...prev }; delete n[`dm_${dmWith}`]; return n; });
  }, [sendAction]);

  useEffect(() => {
    connect();
    const refreshInterval = setInterval(refreshAll, 5000);
    return () => {
      clearInterval(refreshInterval);
      clearTimeout(reconnectTimer.current);
      wsRef.current?.close();
    };
  }, [connect, refreshAll]);

  return {
    connected,
    reconnectAttempt,
    status,
    peers,
    dhtNodes,
    stats,
    knownNetworks,
    logs,
    channels,
    messages,
    dmConversations,
    friends,
    dhtDetail,
    typingUsers,
    unreadCounts,
    settings,
    inviteCode,
    transfers,
    channelCursors,
    channelHasMorePrev,
    channelHasMoreNext,
    addLog,
    connectToPeer,
    pingPeer,
    joinNetworkByName,
    createNetworkBackend: createNetwork,
    sendChat,
    sendFile,
    shareFile,
    disconnectPeer,
    saveConfig,
    removeNetwork,
    refreshAll,
    refreshPeers,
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
    markRead,
  };
}

export function backendPeersToFrontend(backendPeers: BackendPeer[]): Peer[] {
  return backendPeers.map(p => ({
    id: p.nodeId,
    name: p.nodeId.slice(0, 8),
    virtualIp: p.virtualIp,
    status: (p.isAlive ? 'connected' : 'disconnected') as 'connected' | 'disconnected',
    latency: p.latencyMs || undefined,
    jitter: p.jitterMs || undefined,
    packetLoss: p.packetLoss || undefined,
    lastSeen: new Date(p.connectedAt)
  }));
}

export function backendDhtToFrontend(dhtNodes: BackendDhtNode[]): DHTNode[] {
  return dhtNodes.map(n => ({
    nodeId: n.nodeId,
    ip: n.endpoint.split(':')[0],
    port: parseInt(n.endpoint.split(':')[1] || '0'),
    lastSeen: new Date(n.lastSeen)
  }));
}
