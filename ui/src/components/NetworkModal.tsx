import { useState } from 'react';
import { X, Plus, Lock, Globe, Copy, Check } from 'lucide-react';

interface Props {
  mode: 'create' | 'join';
  onClose: () => void;
  onCreate: (name: string, password: string, description: string) => void;
  onJoin: (name: string, password: string) => void;
}

export default function NetworkModal({ mode, onClose, onCreate, onJoin }: Props) {
  const [name, setName] = useState('');
  const [password, setPassword] = useState('');
  const [description, setDescription] = useState('');
  const [copied, setCopied] = useState(false);
  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!name.trim()) return;
    if (mode === 'create') onCreate(name.trim(), password, description);
    else onJoin(name.trim(), password);
    onClose();
  };
  return (
    <div className="fixed inset-0 bg-black/60 backdrop-blur-sm flex items-center justify-center z-50" onClick={onClose}>
      <div className="w-full max-w-md bg-[#1a1f2e] border border-white/10 rounded-2xl shadow-2xl overflow-hidden" onClick={e => e.stopPropagation()}>
        <div className="px-6 py-4 border-b border-white/5 flex items-center justify-between">
          <div className="flex items-center gap-2.5">
            <div className="w-7 h-7 rounded-lg bg-blue-500/20 flex items-center justify-center">
              {mode === 'create' ? <Plus size={14} className="text-blue-400" /> : <Globe size={14} className="text-blue-400" />}
            </div>
            <h3 className="text-base font-semibold text-white">{mode === 'create' ? 'Create New Network' : 'Join Network'}</h3>
          </div>
          <button onClick={onClose} className="text-gray-500 hover:text-gray-300 p-1 rounded transition-colors"><X size={16} /></button>
        </div>
        <form onSubmit={handleSubmit} className="px-6 py-5 space-y-4">
          {mode === 'join' && (
            <div className="bg-[#5865f2]/10 border border-[#5865f2]/20 rounded-lg px-4 py-3">
              <p className="text-xs text-blue-300 mb-2">Paste an invite code from a friend. Format: <code className="bg-white/10 px-1 rounded text-[10px]">P2PVPN:network:ip:port</code></p>
              <p className="text-[10px] text-gray-500">Or just enter the IP:port of a peer on your local network.</p>
            </div>
          )}
          <div>
            <label className="block text-xs font-medium text-gray-400 mb-1.5">
              {mode === 'create' ? 'Network Name' : 'Invite Code or IP:port'}
            </label>
            <input autoFocus type="text"
              placeholder={mode === 'create' ? 'My Gaming Network' : 'P2PVPN:MyNetwork:192.168.1.5:9876'}
              value={name} onChange={e => setName(e.target.value)}
              className="w-full px-3 py-2.5 rounded-lg bg-white/5 border border-white/10 text-white text-sm placeholder-gray-600 focus:outline-none focus:border-blue-500/50 transition-colors font-mono" />
          </div>
          {mode === 'create' && (
            <>
              <div>
                <label className="block text-xs font-medium text-gray-400 mb-1.5">Password (optional)</label>
                <input type="password" placeholder="Leave empty for open network" value={password} onChange={e => setPassword(e.target.value)} className="w-full px-3 py-2.5 rounded-lg bg-white/5 border border-white/10 text-white text-sm placeholder-gray-600 focus:outline-none focus:border-blue-500/50 transition-colors" />
              </div>
              <div>
                <label className="block text-xs font-medium text-gray-400 mb-1.5">Description (optional)</label>
                <input type="text" placeholder="Describe your network" value={description} onChange={e => setDescription(e.target.value)} className="w-full px-3 py-2.5 rounded-lg bg-white/5 border border-white/10 text-white text-sm placeholder-gray-600 focus:outline-none focus:border-blue-500/50 transition-colors" />
              </div>
            </>
          )}
          <div className="flex gap-3 pt-1">
            <button type="button" onClick={onClose} className="flex-1 py-2.5 rounded-lg bg-white/5 hover:bg-white/10 text-gray-300 text-sm font-medium transition-colors border border-white/10">Cancel</button>
            <button type="submit" disabled={!name.trim()} className="flex-1 py-2.5 rounded-lg bg-blue-600 hover:bg-blue-500 disabled:opacity-40 disabled:cursor-not-allowed text-white text-sm font-medium transition-colors">{mode === 'create' ? 'Create Network' : 'Join'}</button>
          </div>
        </form>
      </div>
    </div>
  );
}
