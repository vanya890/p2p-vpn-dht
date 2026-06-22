import { useState, useEffect, useCallback, useRef } from 'react';
import { Peer, LogEntry, TunnelStats, DHTNode } from '../types';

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
  const [status, setStatus] = useState<BackendStatus | null>(null);
  const [peers, setPeers] = useState<BackendPeer[]>([]);
  const [dhtNodes, setDhtNodes] = useState<BackendDhtNode[]>([]);
  const [stats, setStats] = useState<BackendStats | null>(null);
  const [knownNetworks, setKnownNetworks] = useState<string[]>([]);
  const [logs, setLogs] = useState<LogEntry[]>([]);
  const wsRef = useRef<WebSocket | null>(null);
  const reconnectTimer = useRef<number | undefined>(undefined);
  const logIdRef = useRef(100);

  const addLog = useCallback((level: LogEntry['level'], message: string, source?: string) => {
    setLogs(prev => [{
      id: String(logIdRef.current++),
      timestamp: new Date(),
      level,
      message,
      source
    }, ...prev].slice(0, 200));
  }, []);

  const sendAction = useCallback((action: string, data?: Record<string, unknown>) => {
    if (wsRef.current?.readyState === WebSocket.OPEN) {
      wsRef.current.send(JSON.stringify({ action, ...data }));
    }
  }, []);

  const connect = useCallback(() => {
    if (wsRef.current?.readyState === WebSocket.OPEN) return;

    try {
      const ws = new WebSocket(WS_URL);
      wsRef.current = ws;

      ws.onopen = () => {
        setConnected(true);
        addLog('info', 'Connected to P2P VPN backend', 'BRIDGE');
        sendAction('get_status');
        sendAction('get_peers');
        sendAction('get_dht');
        sendAction('get_stats');
        sendAction('get_networks');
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
          } else           if (data.event === 'stats_update') {
            setStats(data.data);
          } else if (data.event === 'chat_message') {
            addLog('info', `[Chat] ${data.data.sender}: ${data.data.text}`, 'CHAT');
          } else if (data.event === 'file_announced') {
            addLog('info', `[File] ${data.data.sender} sharing: ${data.data.fileName}`, 'FILE');
          } else if (data.networks !== undefined && Array.isArray(data.networks)) {
            setKnownNetworks(data.networks);
          } else if (data.nodeId !== undefined && data.virtualIp !== undefined && data.network !== undefined) {
            setStatus(data);
          } else if (Array.isArray(data) && data.length > 0 && data[0].endpoint !== undefined) {
            if (data[0].connectedAt !== undefined) {
              setPeers(data);
            } else {
              setDhtNodes(data);
            }
          }
        } catch {}
      };

      ws.onclose = () => {
        setConnected(false);
        addLog('warn', 'Disconnected from backend', 'BRIDGE');
        reconnectTimer.current = window.setTimeout(connect, 3000);
      };

      ws.onerror = () => {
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
  }, [sendAction, addLog]);

  const removeNetwork = useCallback((name: string) => {
    sendAction('remove_network', { name });
    addLog('warn', `Removed network: ${name}`, 'SYSTEM');
  }, [sendAction, addLog]);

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
    status,
    peers,
    dhtNodes,
    stats,
    knownNetworks,
    logs,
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
    refreshPeers
  };
}

export function backendPeersToFrontend(backendPeers: BackendPeer[]): Peer[] {
  return backendPeers.map(p => ({
    id: p.nodeId,
    name: p.nodeId.slice(0, 8),
    virtualIp: p.virtualIp,
    status: (p.isAlive ? 'connected' : 'disconnected') as 'connected' | 'disconnected',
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
