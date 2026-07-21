import { Network, TunnelStats } from '../types';
import { Wifi, WifiOff, Shield, Users, Activity, Key, Globe, ChevronDown, Trash2, LogOut } from 'lucide-react';
import { useState, memo, useMemo, useCallback } from 'react';

interface Props { network: Network; stats: TunnelStats; onLeave: () => void; onDelete: () => void; }

function formatBytes(b: number) { if (b < 1048576) return `${(b/1024).toFixed(1)} KB`; return `${(b/1048576).toFixed(1)} MB`; }
function formatUptime(s: number) { return `${Math.floor(s/3600)}h ${Math.floor((s%3600)/60)}m ${s%60}s`; }

function NetworkHeader({ network, stats, onLeave, onDelete }: Props) {
  const [menuOpen, setMenuOpen] = useState(false);
  const connectedPeers = useMemo(() => network.peers.filter(p => p.status === 'connected').length, [network.peers]);

  const handleMenuToggle = useCallback(() => {
    setMenuOpen(open => !open);
  }, []);

  return (
    <div className="bg-[#1e2435] border-b border-white/5 px-6 py-4">
      <div className="flex items-start justify-between gap-4">
        <div className="flex items-center gap-4">
          <div className={`w-10 h-10 rounded-xl flex items-center justify-center flex-shrink-0 shadow-lg ${network.status === 'online' ? 'bg-blue-500/20 shadow-blue-500/10' : 'bg-gray-700'}`}>
            {network.status === 'online' ? <Wifi size={18} className="text-blue-400" /> : <WifiOff size={18} className="text-gray-400" />}
          </div>
          <div>
            <div className="flex items-center gap-2">
              <h2 className="text-lg font-semibold text-white">{network.name}</h2>
              {network.isOwner && <span className="px-1.5 py-0.5 rounded text-[10px] bg-blue-500/20 text-blue-300 font-medium">Owner</span>}
              <div className={`flex items-center gap-1 text-xs px-2 py-0.5 rounded-full ${network.status === 'online' ? 'bg-emerald-500/10 text-emerald-400' : 'bg-gray-700 text-gray-400'}`}>
                <span className={`w-1.5 h-1.5 rounded-full ${network.status === 'online' ? 'bg-emerald-400' : 'bg-gray-500'}`} />{network.status}
              </div>
            </div>
            {network.description && <p className="text-xs text-gray-500 mt-0.5">{network.description}</p>}
            <div className="flex items-center gap-3 mt-1">
              <span className="text-xs text-gray-500 flex items-center gap-1"><Globe size={10} /><code className="font-mono text-blue-300">{network.myVirtualIp}</code></span>
              <span className="text-xs text-gray-500 flex items-center gap-1"><Shield size={10} />{network.encryption}</span>
              <span className="text-xs text-gray-500">DHT + PEX</span>
            </div>
          </div>
        </div>
        <div className="flex items-center gap-4">
          <div className="hidden lg:flex items-center gap-3">
            {[{icon:<Users size={11}/>,label:'Peers',value:`${connectedPeers}/${network.peers.length}`},{icon:<Activity size={11}/>,label:'Uptime',value:formatUptime(stats.uptime)},{icon:<Key size={11}/>,label:'UP',value:formatBytes(stats.bytesSent),color:'text-blue-300'},{icon:<Key size={11}/>,label:'DOWN',value:formatBytes(stats.bytesReceived),color:'text-emerald-300'}].map((s,i) => (
              <div key={i} className="flex items-center gap-1.5 bg-white/5 rounded-lg px-2.5 py-1.5">
                <span className="text-gray-500">{s.icon}</span>
                <span className="text-[10px] text-gray-500">{s.label}</span>
                <span className={`text-xs font-mono font-medium ${(s as {color?:string}).color ?? 'text-gray-300'}`}>{s.value}</span>
              </div>
            ))}
          </div>
          <div className="relative">
            <button onClick={handleMenuToggle} className="flex items-center gap-1 px-3 py-1.5 rounded-lg bg-white/5 hover:bg-white/10 text-gray-300 text-xs font-medium transition-colors border border-white/10">Manage<ChevronDown size={12} /></button>
            {menuOpen && (
              <div className="absolute right-0 top-9 w-44 bg-[#252b3b] border border-white/10 rounded-xl shadow-2xl z-50 overflow-hidden py-1" onMouseLeave={() => setMenuOpen(false)}>
                <button className="w-full flex items-center gap-2 px-4 py-2.5 text-xs text-red-400 hover:bg-red-500/10 transition-colors" onClick={() => { if (network.isOwner) { onDelete(); } else { onLeave(); } setMenuOpen(false); }}>
                  {network.isOwner ? <Trash2 size={13} /> : <LogOut size={13} />}
                  {network.isOwner ? 'Delete network' : 'Leave network'}
                </button>
              </div>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}

export default memo(NetworkHeader);
