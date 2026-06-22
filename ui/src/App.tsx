import { useState, useEffect, useMemo, useCallback } from 'react';
import { useAppState } from './hooks/useAppState';
import { useBackend, backendPeersToFrontend, backendDhtToFrontend } from './hooks/useBackend';
import Titlebar from './components/Titlebar';
import Sidebar from './components/Sidebar';
import NetworkHeader from './components/NetworkHeader';
import PeerTable from './components/PeerTable';
import NetworkModal from './components/NetworkModal';
import SettingsPanel from './components/SettingsPanel';
import DHTPanel from './components/DHTPanel';
import LogPanel from './components/LogPanel';
import StatsBar from './components/StatsBar';
import { MOCK_DHT_NODES } from './data/mockData';
import { LayoutGrid, Activity, ChevronRight, ChevronDown, Wifi, WifiOff, MessageSquare } from 'lucide-react';
import type { Network } from './types';

type Tab = 'peers' | 'dht';

function buildBackendNetwork(name: string, peers: ReturnType<typeof backendPeersToFrontend>, virtualIp: string): Network {
  return {
    id: name,
    name,
    virtualSubnet: virtualIp ? virtualIp.replace(/\.\d+$/, '.0/24') : '10.x.x.0/24',
    myVirtualIp: virtualIp,
    status: 'online',
    peers,
    createdAt: new Date(),
    isOwner: true,
    memberCount: peers.length + 1,
    maxMembers: 100,
    encryption: 'AES-256',
    dhtBootstrap: [],
  };
}

export default function App() {
  const { networks: mockNetworks, settings, stats, logs: mockLogs, isCreatingNetwork, setIsCreatingNetwork, isJoiningNetwork, setIsJoiningNetwork, createNetwork, joinNetwork, leaveNetwork, togglePeerConnection, updateSettings, deletePeer, addLog } = useAppState();
  const backend = useBackend();
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [tab, setTab] = useState<Tab>('peers');
  const [logExpanded, setLogExpanded] = useState(true);
  const [chatText, setChatText] = useState('');
  const [selectedNetworkId, setSelectedNetworkId] = useState('');
  const [localNetworks, setLocalNetworks] = useState<Network[]>([]);

  const useRealBackend = backend.connected;

  const peers = useMemo(() => backendPeersToFrontend(backend.peers), [backend.peers]);
  const virtualIp = backend.status?.virtualIp ?? '';

  // Sync local networks from backend knownNetworks
  useEffect(() => {
    if (!useRealBackend || !backend.connected) return;
    const known = backend.knownNetworks;
    if (known.length === 0 && backend.status) {
      const defaultNet = buildBackendNetwork(backend.status.network, peers, virtualIp);
      setLocalNetworks(prev => {
        const existing = prev.filter(n => n.name === backend.status!.network);
        if (existing.length > 0) {
          return prev.map(n => n.name === backend.status!.network ? { ...n, peers, myVirtualIp: virtualIp } : n);
        }
        return [defaultNet, ...prev];
      });
    } else {
      setLocalNetworks(prev => {
        const updated = known.map(name => {
          const existing = prev.find(n => n.name === name);
          return existing ? { ...existing, peers, myVirtualIp: virtualIp } : buildBackendNetwork(name, peers, virtualIp);
        });
        // Keep any optimistic networks not yet in backend list
        for (const n of prev) {
          if (!updated.find(u => u.name === n.name)) {
            updated.push(n);
          }
        }
        return updated;
      });
    }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [useRealBackend, backend.connected, backend.knownNetworks.length, backend.status?.network]);

  const networks = useRealBackend ? localNetworks : mockNetworks;

  const totalConnected = useRealBackend ? backend.peers.length : mockNetworks.reduce((sum, n) => sum + n.peers.filter(p => p.status === 'connected').length, 0);
  const displayLogs = useRealBackend ? [...backend.logs, ...mockLogs].sort((a, b) => b.timestamp.getTime() - a.timestamp.getTime()).slice(0, 200) : mockLogs;

  const realStats = backend.stats ? {
    bytesSent: backend.stats.bytesSent,
    bytesReceived: backend.stats.bytesReceived,
    packetsSent: backend.stats.packetsSent,
    packetsReceived: backend.stats.packetsReceived,
    uptime: backend.stats.uptime,
  } : stats;

  const effectiveSelectedNetwork = useMemo(() => {
    return networks.find(n => n.id === selectedNetworkId) ?? null;
  }, [networks, selectedNetworkId]);

  // Auto-select first network when none selected
  useEffect(() => {
    if (networks.length > 0 && !selectedNetworkId) {
      setSelectedNetworkId(networks[0].id);
    }
  }, [networks, selectedNetworkId]);

  const handleRealCreate = useCallback((name: string, _password: string, _desc: string) => {
    backend.createNetworkBackend(name);
    addLog('info', `Network "${name}" created — discovering peers via DHT...`, 'SYSTEM');
    // Optimistically add to local networks immediately
    setLocalNetworks(prev => {
      if (prev.find(n => n.name === name)) return prev;
      return [...prev, buildBackendNetwork(name, peers, virtualIp)];
    });
    // Re-fetch from backend after a moment
    setTimeout(() => backend.refreshAll(), 500);
  }, [backend, addLog, peers, virtualIp]);

  const handleRealJoin = useCallback((name: string, _password: string) => {
    backend.joinNetworkByName(name);
    addLog('info', `Joining network "${name}" — searching for peers...`, 'SYSTEM');
    // Optimistically add to local networks immediately
    setLocalNetworks(prev => {
      if (prev.find(n => n.name === name)) return prev;
      return [...prev, buildBackendNetwork(name, peers, virtualIp)];
    });
    setTimeout(() => backend.refreshAll(), 500);
  }, [backend, addLog, peers, virtualIp]);

  const handleDeleteNetwork = useCallback((id: string) => {
    setLocalNetworks(prev => prev.filter(n => n.id !== id));
    if (selectedNetworkId === id) {
      setSelectedNetworkId(localNetworks.find(n => n.id !== id)?.id ?? '');
    }
    if (useRealBackend) backend.removeNetwork(id);
    addLog('warn', `Removed network "${id}"`, 'SYSTEM');
  }, [localNetworks, selectedNetworkId, addLog, useRealBackend, backend]);

  useEffect(() => {
    if (useRealBackend && backend.status) {
      backend.addLog('info', `Backend connected: ${backend.status.nodeId}`, 'SYSTEM');
    }
  }, [useRealBackend]);

  const handleSendChat = () => {
    if (!chatText.trim()) return;
    backend.sendChat(chatText.trim());
    setChatText('');
  };

  return (
    <div className="h-screen flex flex-col bg-[#131826] overflow-hidden">
      <Titlebar settings={settings} onOpenSettings={() => setSettingsOpen(true)} connectionCount={totalConnected} />
      {useRealBackend && (
        <div className="flex items-center gap-2 px-4 py-1.5 bg-green-500/10 border-b border-green-500/20">
          <Wifi size={12} className="text-green-400" />
          <span className="text-[10px] text-green-400 font-medium">Connected to P2P VPN backend</span>
          <span className="text-[10px] text-green-300/60">NodeId: {backend.status?.nodeId} | IP: {backend.status?.virtualIp} | DHT: {backend.status?.dhtCount} peers</span>
        </div>
      )}
      {!useRealBackend && (
        <div className="flex items-center gap-2 px-4 py-1.5 bg-yellow-500/10 border-b border-yellow-500/20">
          <WifiOff size={12} className="text-yellow-400" />
          <span className="text-[10px] text-yellow-400 font-medium">Backend offline - running in demo mode</span>
        </div>
      )}
      <div className="flex flex-1 min-h-0">
        <Sidebar networks={networks} selectedId={selectedNetworkId} onSelect={setSelectedNetworkId} onCreateNetwork={() => setIsCreatingNetwork(true)} onJoinNetwork={() => setIsJoiningNetwork(true)} />
        <main className="flex-1 flex flex-col min-w-0">
          {effectiveSelectedNetwork ? (
            <>
              <NetworkHeader network={effectiveSelectedNetwork} stats={realStats} onLeave={() => leaveNetwork(selectedNetworkId)} onDelete={() => handleDeleteNetwork(selectedNetworkId)} />
              <div className="flex items-center gap-1 px-6 pt-3 border-b border-white/5 bg-[#161b28] flex-shrink-0">
                <TabBtn icon={<LayoutGrid size={12} />} label="Members" count={useRealBackend ? backend.peers.length : effectiveSelectedNetwork.peers.length + 1} active={tab === 'peers'} onClick={() => setTab('peers')} />
                <TabBtn icon={<Activity size={12} />} label="DHT Nodes" count={useRealBackend ? backend.dhtNodes.length : MOCK_DHT_NODES.length} active={tab === 'dht'} onClick={() => setTab('dht')} />
              </div>
              <div className="flex-1 overflow-auto bg-[#161b28]">
                {tab === 'peers' && (
                  useRealBackend
                    ? <PeerTable peers={peers} myVirtualIp={virtualIp} onToggle={(p) => {}} onDelete={(p) => backend.disconnectPeer(p.virtualIp)} />
                    : <PeerTable peers={effectiveSelectedNetwork.peers} myVirtualIp={effectiveSelectedNetwork.myVirtualIp} onToggle={p => togglePeerConnection(selectedNetworkId, p)} onDelete={p => deletePeer(selectedNetworkId, p)} />
                )}
                {tab === 'dht' && (
                  useRealBackend
                    ? <div className="p-4"><DHTPanel nodes={backendDhtToFrontend(backend.dhtNodes)} /></div>
                    : <div className="p-4"><DHTPanel nodes={MOCK_DHT_NODES} /></div>
                )}
              </div>
              {useRealBackend && (
                <div className="flex-shrink-0 border-t border-white/5 bg-[#111520] px-4 py-2 flex items-center gap-2">
                  <MessageSquare size={14} className="text-gray-500" />
                  <input value={chatText} onChange={e => setChatText(e.target.value)} onKeyDown={e => e.key === 'Enter' && handleSendChat()} placeholder="Type a message..." className="flex-1 bg-transparent text-sm text-white placeholder-gray-600 outline-none" />
                  <button onClick={handleSendChat} className="px-3 py-1 text-xs bg-blue-600 hover:bg-blue-500 text-white rounded-lg transition-colors">Send</button>
                </div>
              )}
              <div className="flex-shrink-0 border-t border-white/5">
                <button onClick={() => setLogExpanded(v => !v)} className="w-full flex items-center gap-2 px-4 py-2 bg-[#111520] hover:bg-[#13182a] transition-colors text-left">
                  {logExpanded ? <ChevronDown size={11} className="text-gray-500" /> : <ChevronRight size={11} className="text-gray-500" />}
                  <span className="text-[10px] uppercase tracking-widest text-gray-500 font-semibold">System Log</span>
                  <span className="text-[10px] bg-white/5 text-gray-500 px-1.5 py-0.5 rounded">{displayLogs.length}</span>
                </button>
                {logExpanded && <LogPanel logs={displayLogs} onClear={() => backend.addLog('info', 'Log cleared', 'UI')} />}
              </div>
              <StatsBar stats={realStats} />
            </>
          ) : (
            <div className="flex-1 flex flex-col items-center justify-center gap-6 text-center px-8">
              <div className="w-16 h-16 rounded-2xl bg-blue-500/10 flex items-center justify-center"><LayoutGrid size={28} className="text-blue-400" /></div>
              <div><h3 className="text-xl font-semibold text-white mb-2">No network selected</h3><p className="text-gray-500 text-sm max-w-sm">Create or join a network via DHT peer discovery.</p></div>
              <div className="flex gap-3">
                <button onClick={() => setIsCreatingNetwork(true)} className="px-5 py-2.5 rounded-xl bg-blue-600 hover:bg-blue-500 text-white text-sm font-medium transition-colors">Create Network</button>
                <button onClick={() => setIsJoiningNetwork(true)} className="px-5 py-2.5 rounded-xl bg-white/5 hover:bg-white/10 text-gray-300 text-sm font-medium transition-colors border border-white/10">Join Network</button>
              </div>
            </div>
          )}
        </main>
      </div>
      {isCreatingNetwork && <NetworkModal mode="create" onClose={() => setIsCreatingNetwork(false)} onCreate={useRealBackend ? handleRealCreate : createNetwork} onJoin={useRealBackend ? handleRealJoin : joinNetwork} />}
      {isJoiningNetwork && <NetworkModal mode="join" onClose={() => setIsJoiningNetwork(false)} onCreate={useRealBackend ? handleRealCreate : createNetwork} onJoin={useRealBackend ? handleRealJoin : joinNetwork} />}
      {settingsOpen && <SettingsPanel settings={settings} onSave={(s) => { updateSettings(s); if (useRealBackend) backend.saveConfig(); }} onClose={() => setSettingsOpen(false)} />}
    </div>
  );
}

function TabBtn({ icon, label, count, active, onClick }: { icon: React.ReactNode; label: string; count: number; active: boolean; onClick: () => void }) {
  return (
    <button onClick={onClick} className={`flex items-center gap-1.5 px-3 py-2 text-xs font-medium border-b-2 transition-colors ${active ? 'border-blue-500 text-white' : 'border-transparent text-gray-500 hover:text-gray-300'}`}>
      {icon}{label}
      <span className={`px-1.5 py-0.5 rounded-full text-[10px] ${active ? 'bg-blue-500/20 text-blue-300' : 'bg-white/5 text-gray-500'}`}>{count}</span>
    </button>
  );
}
