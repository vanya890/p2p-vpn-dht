import { useState } from 'react';
import { useAppState } from './hooks/useAppState';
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
import { LayoutGrid, Activity, ChevronRight, ChevronDown } from 'lucide-react';

type Tab = 'peers' | 'dht';

export default function App() {
  const { networks, selectedNetwork, selectedNetworkId, setSelectedNetworkId, settings, stats, logs, isCreatingNetwork, setIsCreatingNetwork, isJoiningNetwork, setIsJoiningNetwork, createNetwork, joinNetwork, leaveNetwork, togglePeerConnection, updateSettings, deletePeer, addLog } = useAppState();
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [tab, setTab] = useState<Tab>('peers');
  const [logExpanded, setLogExpanded] = useState(true);
  const totalConnected = networks.reduce((sum, n) => sum + n.peers.filter(p => p.status === 'connected').length, 0);

  return (
    <div className="h-screen flex flex-col bg-[#131826] overflow-hidden">
      <Titlebar settings={settings} onOpenSettings={() => setSettingsOpen(true)} connectionCount={totalConnected} />
      <div className="flex flex-1 min-h-0">
        <Sidebar networks={networks} selectedId={selectedNetworkId} onSelect={setSelectedNetworkId} onCreateNetwork={() => setIsCreatingNetwork(true)} onJoinNetwork={() => setIsJoiningNetwork(true)} />
        <main className="flex-1 flex flex-col min-w-0">
          {selectedNetwork ? (
            <>
              <NetworkHeader network={selectedNetwork} stats={stats} onLeave={() => leaveNetwork(selectedNetworkId)} />
              <div className="flex items-center gap-1 px-6 pt-3 border-b border-white/5 bg-[#161b28] flex-shrink-0">
                <TabButton icon={<LayoutGrid size={12} />} label="Members" count={selectedNetwork.peers.length + 1} active={tab === 'peers'} onClick={() => setTab('peers')} />
                <TabButton icon={<Activity size={12} />} label="DHT Nodes" count={MOCK_DHT_NODES.length} active={tab === 'dht'} onClick={() => setTab('dht')} />
              </div>
              <div className="flex-1 overflow-auto bg-[#161b28]">
                {tab === 'peers' && <PeerTable peers={selectedNetwork.peers} myVirtualIp={selectedNetwork.myVirtualIp} onToggle={p => togglePeerConnection(selectedNetworkId, p)} onDelete={p => deletePeer(selectedNetworkId, p)} />}
                {tab === 'dht' && <div className="p-4"><DHTPanel nodes={MOCK_DHT_NODES} /></div>}
              </div>
              <div className="flex-shrink-0 border-t border-white/5">
                <button onClick={() => setLogExpanded(v => !v)} className="w-full flex items-center gap-2 px-4 py-2 bg-[#111520] hover:bg-[#13182a] transition-colors text-left">
                  {logExpanded ? <ChevronDown size={11} className="text-gray-500" /> : <ChevronRight size={11} className="text-gray-500" />}
                  <span className="text-[10px] uppercase tracking-widest text-gray-500 font-semibold">System Log</span>
                  <span className="text-[10px] bg-white/5 text-gray-500 px-1.5 py-0.5 rounded">{logs.length}</span>
                </button>
                {logExpanded && <LogPanel logs={[...logs].reverse()} onClear={() => addLog('info', 'Log cleared', 'UI')} />}
              </div>
              <StatsBar stats={stats} />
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
      {isCreatingNetwork && <NetworkModal mode="create" onClose={() => setIsCreatingNetwork(false)} onCreate={createNetwork} onJoin={joinNetwork} />}
      {isJoiningNetwork && <NetworkModal mode="join" onClose={() => setIsJoiningNetwork(false)} onCreate={createNetwork} onJoin={joinNetwork} />}
      {settingsOpen && <SettingsPanel settings={settings} onSave={updateSettings} onClose={() => setSettingsOpen(false)} />}
    </div>
  );
}

function TabButton({ icon, label, count, active, onClick }: { icon: React.ReactNode; label: string; count: number; active: boolean; onClick: () => void }) {
  return (
    <button onClick={onClick} className={`flex items-center gap-1.5 px-3 py-2 text-xs font-medium border-b-2 transition-colors ${active ? 'border-blue-500 text-white' : 'border-transparent text-gray-500 hover:text-gray-300'}`}>
      {icon}{label}
      <span className={`px-1.5 py-0.5 rounded-full text-[10px] ${active ? 'bg-blue-500/20 text-blue-300' : 'bg-white/5 text-gray-500'}`}>{count}</span>
    </button>
  );
}
