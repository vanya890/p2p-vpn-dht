import { Network, NetworkStatus } from '../types';
import { Shield, Wifi, WifiOff, Users, Plus, LogIn, ChevronRight, Lock, Trash2 } from 'lucide-react';

interface Props {
  networks: Network[];
  selectedId: string;
  onSelect: (id: string) => void;
  onDeleteNetwork: (id: string) => void;
  onCreateNetwork: () => void;
  onJoinNetwork: () => void;
}

const statusDot: Record<NetworkStatus, string> = { online: 'bg-emerald-400', offline: 'bg-gray-400', degraded: 'bg-amber-400' };

export default function Sidebar({ networks, selectedId, onSelect, onDeleteNetwork, onCreateNetwork, onJoinNetwork }: Props) {
  return (
    <aside className="w-64 bg-[#1a1f2e] flex flex-col border-r border-white/5 select-none">
      <div className="px-5 py-4 border-b border-white/5 flex items-center gap-3">
        <div className="w-8 h-8 bg-blue-500 rounded-lg flex items-center justify-center shadow-lg shadow-blue-500/30">
          <Shield size={16} className="text-white" />
        </div>
        <div>
          <div className="text-white font-semibold text-sm tracking-wide">P2P VPN</div>
          <div className="text-[10px] text-blue-400 font-medium tracking-widest uppercase">DHT · PEX</div>
        </div>
      </div>
      <div className="px-4 py-3 flex gap-2 border-b border-white/5">
        <button onClick={onCreateNetwork} className="flex-1 flex items-center justify-center gap-1.5 px-3 py-1.5 rounded-md bg-blue-600 hover:bg-blue-500 text-white text-xs font-medium transition-colors">
          <Plus size={13} /> Create
        </button>
        <button onClick={onJoinNetwork} className="flex-1 flex items-center justify-center gap-1.5 px-3 py-1.5 rounded-md bg-white/5 hover:bg-white/10 text-gray-300 text-xs font-medium transition-colors border border-white/10">
          <LogIn size={13} /> Join
        </button>
      </div>
      <div className="flex-1 overflow-y-auto py-2">
        <div className="px-4 pb-1"><span className="text-[10px] uppercase tracking-widest text-gray-500 font-semibold">Networks</span></div>
        {networks.length === 0 && (
          <div className="px-5 py-8 text-center"><WifiOff size={28} className="mx-auto text-gray-600 mb-2" /><p className="text-xs text-gray-500">No networks yet</p></div>
        )}
        {networks.map(net => {
          const isSelected = net.id === selectedId;
          const connectedPeers = net.peers.filter(p => p.status === 'connected').length;
          return (
            <div key={net.id} className={`w-full flex items-center gap-1 px-4 py-2.5 text-left transition-all group ${isSelected ? 'bg-blue-600/20 border-r-2 border-blue-500' : 'hover:bg-white/5'}`} onClick={() => onSelect(net.id)}>
              <div className="flex items-center gap-3 flex-1 min-w-0 cursor-pointer">
                <div className={`w-8 h-8 rounded-lg flex items-center justify-center flex-shrink-0 ${isSelected ? 'bg-blue-500/30' : 'bg-white/5'}`}>
                  {net.status === 'online' ? <Wifi size={14} className={isSelected ? 'text-blue-300' : 'text-gray-400'} /> : <WifiOff size={14} className="text-gray-500" />}
                </div>
                <div className="flex-1 min-w-0">
                  <div className={`text-sm font-medium truncate ${isSelected ? 'text-white' : 'text-gray-300'}`}>{net.name}</div>
                  <div className="flex items-center gap-1.5 mt-0.5">
                    <div className={`w-1.5 h-1.5 rounded-full flex-shrink-0 ${statusDot[net.status]}`} />
                    <span className="text-[10px] text-gray-500 truncate">{connectedPeers}/{net.peers.length} peers</span>
                    {net.password && <Lock size={9} className="text-gray-600" />}
                  </div>
                </div>
                {isSelected && <ChevronRight size={13} className="text-blue-400 flex-shrink-0" />}
              </div>
              <button onClick={(e) => { e.stopPropagation(); onDeleteNetwork(net.id); }} className="p-1 rounded text-gray-600 hover:text-red-400 hover:bg-red-400/10 transition-colors opacity-0 group-hover:opacity-100 flex-shrink-0" title="Remove network">
                <Trash2 size={12} />
              </button>
            </div>
          );
        })}
      </div>
      <div className="px-4 py-3 border-t border-white/5">
        <div className="flex items-center gap-2 text-[11px] text-gray-500">
          <Users size={11} />
          <span>{networks.reduce((a, n) => a + n.peers.filter(p => p.status === 'connected').length, 0)} peers online</span>
        </div>
      </div>
    </aside>
  );
}
