import { Peer, PeerStatus } from '../types';
import { Monitor, Server, MoreVertical, Trash2, Ban, Copy, CheckCircle, AlertCircle, Clock, WifiOff } from 'lucide-react';
<<<<<<< Updated upstream
import { useState, memo, useCallback, useMemo } from 'react';
=======
import { useState } from 'react';
import { ANIMATION_DURATION } from '../design-system/tokens';
>>>>>>> Stashed changes

interface Props {
  peers: Peer[];
  myVirtualIp: string;
  onToggle: (peerId: string) => void;
  onDelete: (peerId: string) => void;
}

const statusConfig: Record<PeerStatus, { label: string; color: string; icon: React.ReactNode }> = {
  connected: { label: 'Connected', color: 'text-emerald-400', icon: <CheckCircle size={12} /> },
  connecting: { label: 'Connecting', color: 'text-amber-400', icon: <Clock size={12} /> },
  disconnected: { label: 'Disconnected', color: 'text-gray-500', icon: <WifiOff size={12} /> },
  error: { label: 'Error', color: 'text-red-400', icon: <AlertCircle size={12} /> },
};

function OsIcon({ os }: { os?: string }) {
  if (os?.toLowerCase().includes('server')) return <Server size={15} className="text-blue-400" />;
  return <Monitor size={15} className="text-gray-400" />;
}

const PeerRow = memo(function PeerRow({ peer, onToggle, onDelete }: { peer: Peer; onToggle: () => void; onDelete: () => void }) {
  const [menuOpen, setMenuOpen] = useState(false);
  const [copied, setCopied] = useState(false);
  const s = statusConfig[peer.status];
  const copyIp = useCallback(() => { navigator.clipboard.writeText(peer.virtualIp); setCopied(true); setTimeout(() => setCopied(false), 1500); }, [peer.virtualIp]);
  return (
    <tr className="group border-b border-white/5 hover:bg-white/3 transition-colors">
      <td className="px-4 py-3">
        <div className="flex items-center gap-3">
          <div className="w-7 h-7 rounded-md bg-white/5 flex items-center justify-center"><OsIcon os={peer.os} /></div>
          <div>
            <div className="text-sm text-white font-medium">{peer.name}</div>
            {peer.os && <div className="text-[10px] text-gray-500">{peer.os}</div>}
          </div>
        </div>
      </td>
      <td className="px-4 py-3">
        <div className="flex items-center gap-1.5">
          <code className="text-sm text-blue-300 font-mono">{peer.virtualIp}</code>
          <button onClick={copyIp} className="opacity-0 group-hover:opacity-100 transition-opacity duration-[${ANIMATION_DURATION.fast}ms] p-0.5 rounded hover:bg-white/10">
            {copied ? <CheckCircle size={11} className="text-emerald-400" /> : <Copy size={11} className="text-gray-400" />}
          </button>
        </div>
        {peer.realIp && <div className="text-[10px] text-gray-600 font-mono">{peer.realIp}</div>}
      </td>
      <td className="px-4 py-3">
        <div className={`flex items-center gap-1.5 text-xs ${s.color}`}>
          {s.icon}<span>{s.label}</span>
          {peer.status === 'connecting' && <span className="inline-block w-1 h-1 rounded-full bg-amber-400 animate-ping" />}
        </div>
      </td>
      <td className="px-4 py-3">
        {peer.status === 'connected' && peer.latency !== undefined ? (
          <div className={`flex items-center gap-1 text-xs font-mono ${peer.latency < 30 ? 'text-emerald-400' : peer.latency < 80 ? 'text-amber-400' : 'text-red-400'}`}>
            <span className={`w-1.5 h-1.5 rounded-full ${peer.latency < 30 ? 'bg-emerald-400' : peer.latency < 80 ? 'bg-amber-400' : 'bg-red-400'}`} />
            {peer.latency}ms
          </div>
        ) : <span className="text-xs text-gray-600">—</span>}
      </td>
      <td className="px-4 py-3 text-right">
        <div className="flex items-center justify-end gap-1 opacity-0 group-hover:opacity-100 transition-opacity duration-[${ANIMATION_DURATION.fast}ms]">
          <button onClick={onToggle} className={`px-2 py-1 rounded text-xs font-medium transition-colors ${peer.status === 'connected' ? 'bg-red-500/10 text-red-400 hover:bg-red-500/20' : 'bg-emerald-500/10 text-emerald-400 hover:bg-emerald-500/20'}`}>
            {peer.status === 'connected' ? <Ban size={11} /> : <CheckCircle size={11} />}
          </button>
          <div className="relative">
            <button onClick={() => setMenuOpen(o => !o)} className="p-1 rounded hover:bg-white/10 text-gray-400"><MoreVertical size={14} /></button>
            {menuOpen && (
              <div className="absolute right-0 top-7 w-36 bg-[#252b3b] border border-white/10 rounded-lg shadow-2xl z-50 overflow-hidden" onMouseLeave={() => setMenuOpen(false)}>
                <button className="w-full flex items-center gap-2 px-3 py-2 text-xs text-red-400 hover:bg-red-500/10 transition-colors" onClick={() => { onDelete(); setMenuOpen(false); }}>
                  <Trash2 size={12} /> Remove peer
                </button>
              </div>
            )}
          </div>
        </div>
      </td>
    </tr>
  );
});

function PeerTable({ peers, myVirtualIp, onToggle, onDelete }: Props) {
  return (
    <div className="flex-1 overflow-auto" role="region" aria-label="Peer network table">
      {peers.length === 0 ? (
        <div className="flex flex-col items-center justify-center h-48 text-center">
          <WifiOff size={36} className="text-gray-600 mb-3" />
          <p className="text-gray-400 text-sm font-medium">No peers in this network</p>
          <p className="text-gray-600 text-xs mt-1">Share the network name and password to invite others</p>
        </div>
      ) : (
        <table className="w-full" role="table" aria-label="Peers table">
          <thead>
            <tr className="border-b border-white/5">
              <th className="px-4 py-2 text-left text-[11px] uppercase tracking-widest text-gray-500 font-semibold" scope="col">Computer</th>
              <th className="px-4 py-2 text-left text-[11px] uppercase tracking-widest text-gray-500 font-semibold" scope="col">Virtual IP</th>
              <th className="px-4 py-2 text-left text-[11px] uppercase tracking-widest text-gray-500 font-semibold" scope="col">Status</th>
              <th className="px-4 py-2 text-left text-[11px] uppercase tracking-widest text-gray-500 font-semibold" scope="col">Latency</th>
              <th className="px-4 py-2" />
            </tr>
          </thead>
          <tbody>
            <tr className="border-b border-white/5 bg-blue-500/5">
              <td className="px-4 py-3">
                <div className="flex items-center gap-3">
                  <div className="w-7 h-7 rounded-md bg-blue-500/20 flex items-center justify-center"><Monitor size={15} className="text-blue-400" /></div>
                  <div><div className="text-sm text-white font-medium">This computer</div><div className="text-[10px] text-blue-400">You</div></div>
                </div>
              </td>
              <td className="px-4 py-3"><code className="text-sm text-blue-300 font-mono">{myVirtualIp}</code></td>
              <td className="px-4 py-3"><div className="flex items-center gap-1.5 text-xs text-emerald-400"><CheckCircle size={12} /><span>Connected</span></div></td>
              <td className="px-4 py-3"><div className="flex items-center gap-1 text-xs text-emerald-400 font-mono"><span className="w-1.5 h-1.5 rounded-full bg-emerald-400" />0ms</div></td>
              <td />
            </tr>
            {peers.map(peer => <PeerRow key={peer.id} peer={peer} onToggle={() => onToggle(peer.id)} onDelete={() => onDelete(peer.id)} />)}
          </tbody>
        </table>
      )}
    </div>
  );
}

export default memo(PeerTable);
