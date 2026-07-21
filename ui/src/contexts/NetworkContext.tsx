import { createContext, useContext, useState, useCallback, useMemo, type ReactNode } from 'react';
import type { Network, AppSettings, LogEntry, TunnelStats } from '../types';
import { MOCK_NETWORKS, DEFAULT_SETTINGS, MOCK_STATS, MOCK_LOGS } from '../data/mockData';

interface NetworkContextType {
  networks: Network[];
  selectedNetwork: Network | undefined;
  selectedNetworkId: string;
  setSelectedNetworkId: (id: string) => void;
  settings: AppSettings;
  stats: TunnelStats;
  logs: LogEntry[];
  isCreatingNetwork: boolean;
  setIsCreatingNetwork: (value: boolean) => void;
  isJoiningNetwork: boolean;
  setIsJoiningNetwork: (value: boolean) => void;
  createNetwork: (name: string, password: string, description: string) => void;
  joinNetwork: (name: string, password: string) => void;
  leaveNetwork: (networkId: string) => void;
  togglePeerConnection: (networkId: string, peerId: string) => void;
  updateSettings: (partial: Partial<AppSettings>) => void;
  deletePeer: (networkId: string, peerId: string) => void;
  addLog: (level: LogEntry['level'], message: string, source?: string) => void;
}

const NetworkContext = createContext<NetworkContextType | undefined>(undefined);

export function NetworkProvider({ children }: { children: ReactNode }) {
  const [networks, setNetworks] = useState<Network[]>(MOCK_NETWORKS);
  const [selectedNetworkId, setSelectedNetworkId] = useState<string>(MOCK_NETWORKS[0].id);
  const [settings] = useState<AppSettings>(DEFAULT_SETTINGS);
  const [stats] = useState<TunnelStats>(MOCK_STATS);
  const [logs, setLogs] = useState<LogEntry[]>(MOCK_LOGS);
  const [isCreatingNetwork, setIsCreatingNetwork] = useState(false);
  const [isJoiningNetwork, setIsJoiningNetwork] = useState(false);
  const logIdRef = useMemo(() => ({ current: 100 }), []);

  const addLog = useCallback((level: LogEntry['level'], message: string, source?: string) => {
    const entry: LogEntry = { id: String(logIdRef.current++), timestamp: new Date(), level, message, source };
    setLogs(prev => [entry, ...prev].slice(0, 200));
  }, [logIdRef]);

  const selectedNetwork = useMemo(() => networks.find(n => n.id === selectedNetworkId) ?? networks[0], [networks, selectedNetworkId]);

  const createNetwork = useCallback((name: string, password: string, description: string) => {
    const id = Math.random().toString(36).slice(2, 18).toUpperCase();
    const subnet = `26.${Math.floor(Math.random() * 200) + 50}.0.0/24`;
    const newNet: Network = {
      id,
      name,
      description,
      password,
      virtualSubnet: subnet,
      myVirtualIp: subnet.replace('/24', '').replace('.0.0', '.0.1'),
      status: 'online',
      peers: [],
      createdAt: new Date(),
      isOwner: true,
      memberCount: 1,
      maxMembers: 100,
      encryption: settings.encryption,
      dhtBootstrap: settings.dhtBootstrapNodes,
    };
    setNetworks(prev => [...prev, newNet]);
    setSelectedNetworkId(id);
    addLog('info', `Network "${name}" created. DHT infohash published.`, 'DHT');
    addLog('info', `TAP adapter configured: ${subnet}`, 'TAP');
  }, [settings, addLog]);

  const joinNetwork = useCallback((name: string, password: string) => {
    const existing = networks.find(n => n.name === name);
    if (existing) {
      setSelectedNetworkId(existing.id);
      addLog('warn', `Already a member of "${name}"`, 'NETWORK');
      return;
    }
    const id = Math.random().toString(36).slice(2, 18).toUpperCase();
    const subnet = `26.${Math.floor(Math.random() * 200) + 50}.0.0/24`;
    const newNet: Network = {
      id,
      name,
      description: 'Joined via DHT peer discovery',
      password,
      virtualSubnet: subnet,
      myVirtualIp: subnet.replace('/24', '').replace('.0.0', '.0.' + (Math.floor(Math.random() * 200) + 10)),
      status: 'online',
      peers: [],
      createdAt: new Date(),
      isOwner: false,
      memberCount: 1,
      maxMembers: 100,
      encryption: 'AES-256',
      dhtBootstrap: settings.dhtBootstrapNodes,
    };
    setNetworks(prev => [...prev, newNet]);
    setSelectedNetworkId(id);
    addLog('info', `Searching DHT for network "${name}"...`, 'DHT');
    setTimeout(() => addLog('info', `Found 1 peer via DHT, initiating PEX handshake`, 'PEX'), 800);
    setTimeout(() => addLog('info', `Joined network "${name}" successfully`, 'NETWORK'), 1600);
  }, [networks, settings, addLog]);

  const leaveNetwork = useCallback((networkId: string) => {
    const net = networks.find(n => n.id === networkId);
    setNetworks(prev => prev.filter(n => n.id !== networkId));
    if (selectedNetworkId === networkId && networks.length > 1) {
      setSelectedNetworkId(networks.filter(n => n.id !== networkId)[0]?.id ?? '');
    }
    if (net) addLog('info', `Left network "${net.name}"`, 'NETWORK');
  }, [networks, selectedNetworkId, addLog]);

  const togglePeerConnection = useCallback((networkId: string, peerId: string) => {
    setNetworks(prev => prev.map(net => {
      if (net.id !== networkId) return net;
      return {
        ...net,
        peers: net.peers.map(p => p.id !== peerId ? p : { ...p, status: p.status === 'connected' ? 'disconnected' : 'connecting' }),
      };
    }));
  }, []);

  const updateSettings = useCallback((partial: Partial<AppSettings>) => {
    setSettings(prev => ({ ...prev, ...partial }));
    addLog('info', 'Settings updated', 'CONFIG');
  }, [addLog]);

  const deletePeer = useCallback((networkId: string, peerId: string) => {
    setNetworks(prev => prev.map(net => {
      if (net.id !== networkId) return net;
      const peer = net.peers.find(p => p.id === peerId);
      if (peer) addLog('info', `Removed peer ${peer.name} from network`, 'NETWORK');
      return { ...net, peers: net.peers.filter(p => p.id !== peerId) };
    }));
  }, [addLog]);

  return (
    <NetworkContext.Provider
      value={{
        networks,
        selectedNetwork,
        selectedNetworkId,
        setSelectedNetworkId,
        settings,
        stats,
        logs,
        isCreatingNetwork,
        setIsCreatingNetwork,
        isJoiningNetwork,
        setIsJoiningNetwork,
        createNetwork,
        joinNetwork,
        leaveNetwork,
        togglePeerConnection,
        updateSettings,
        deletePeer,
        addLog,
      }}
    >
      {children}
    </NetworkContext.Provider>
  );
}

export function useNetwork() {
  const context = useContext(NetworkContext);
  if (!context) {
    throw new Error('useNetwork must be used within a NetworkProvider');
  }
  return context;
}
