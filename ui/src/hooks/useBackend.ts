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

export function useBackend() {
  const [connected, setConnected] = useState(false);
  const [status, setStatus] = useState<BackendStatus | null>(null);
  const [peers, setPeers] = useState<BackendPeer[]>([]);
  const [dhtNodes, setDhtNodes] = useState<BackendDhtNode[]>([]);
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

  const connect = useCallback(() => {
    if (wsRef.current?.readyState === WebSocket.OPEN) return;

    try {
      const ws = new WebSocket(WS_URL);
      wsRef.current = ws;

      ws.onopen = () => {
        setConnected(true);
        addLog('info', 'Connected to P2P VPN backend', 'BRIDGE');
        ws.send(JSON.stringify({ action: 'get_status' }));
        ws.send(JSON.stringify({ action: 'get_peers' }));
        ws.send(JSON.stringify({ action: 'get_dht' }));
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
  }, [addLog]);

  const refreshPeers = useCallback(() => {
    if (wsRef.current?.readyState === WebSocket.OPEN) {
      wsRef.current.send(JSON.stringify({ action: 'get_peers' }));
      wsRef.current.send(JSON.stringify({ action: 'get_status' }));
    }
  }, []);

  const refreshAll = useCallback(() => {
    if (wsRef.current?.readyState === WebSocket.OPEN) {
      wsRef.current.send(JSON.stringify({ action: 'get_status' }));
      wsRef.current.send(JSON.stringify({ action: 'get_peers' }));
      wsRef.current.send(JSON.stringify({ action: 'get_dht' }));
    }
  }, []);

  const connectToPeer = useCallback((address: string) => {
    if (wsRef.current?.readyState === WebSocket.OPEN) {
      wsRef.current.send(JSON.stringify({ action: 'connect', address }));
      addLog('info', `Connecting to ${address}...`, 'DHT');
    }
  }, [addLog]);

  const pingPeer = useCallback((ip: string) => {
    if (wsRef.current?.readyState === WebSocket.OPEN) {
      wsRef.current.send(JSON.stringify({ action: 'ping', ip }));
    }
  }, []);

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
    logs,
    addLog,
    connectToPeer,
    pingPeer,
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
