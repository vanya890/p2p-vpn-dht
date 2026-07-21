import { useState, useCallback, useEffect } from 'react';
import { Peer, DHTNode } from '../../../types';
import type { BackendPeer, BackendDhtNode } from './useBackendState';

interface BackendStatus {
  nodeId: string;
  virtualIp: string;
  network: string;
  peerCount: number;
  dhtCount: number;
  udpPort: number;
}

export interface PeerDiscoveryResult {
  peers: Peer[];
  dhtNodes: DHTNode[];
  status: BackendStatus | null;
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

export function usePeerDiscovery(wsRef: React.RefObject<WebSocket>) {
  const [peers, setPeers] = useState<Peer[]>([]);
  const [dhtNodes, setDhtNodes] = useState<DHTNode[]>([]);
  const [status, setStatus] = useState<BackendStatus | null>(null);

  const sendAction = useCallback((action: string, data?: Record<string, unknown>) => {
    if (wsRef.current?.readyState === WebSocket.OPEN) {
      wsRef.current.send(JSON.stringify({ action, ...data }));
    }
  }, [wsRef]);

  const connectToPeer = useCallback((address: string) => {
    sendAction('connect', { address });
  }, [sendAction]);

  const pingPeer = useCallback((ip: string) => {
    sendAction('ping', { ip });
  }, [sendAction]);

  const disconnectPeer = useCallback((ip: string) => {
    sendAction('disconnect', { ip });
  }, [sendAction]);

  const refreshPeers = useCallback(() => {
    sendAction('get_peers');
    sendAction('get_status');
  }, [sendAction]);

  const refreshAll = useCallback(() => {
    sendAction('get_status');
    sendAction('get_peers');
    sendAction('get_dht');
  }, [sendAction]);

  useEffect(() => {
    if (wsRef.current?.readyState === WebSocket.OPEN) {
      refreshAll();
    }
  }, [wsRef, refreshAll]);

  return {
    peers,
    setPeers,
    dhtNodes,
    setDhtNodes,
    status,
    setStatus,
    connectToPeer,
    pingPeer,
    disconnectPeer,
    refreshPeers,
    refreshAll
  };
}

export default usePeerDiscovery;
