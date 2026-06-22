import { useState } from 'react';
import { X, Settings, User, Wifi, MessageSquare, FolderOpen, Shield, MapPin } from 'lucide-react';
import type { AppSettings } from '../types';

const AVATAR_COLORS = ['#5865f2', '#eb459e', '#fee75c', '#57f287', '#ed4245', '#f47b67', '#e9a040', '#9b59b6'];

interface SettingsModalProps {
  settings: AppSettings | null;
  networkInfo: { nodeId: string; virtualIp: string; network: string; peerCount: number; dhtCount: number } | null;
  onSave: (partial: Partial<AppSettings>) => void;
  onClose: () => void;
}

export default function SettingsModal({ settings, networkInfo, onSave, onClose }: SettingsModalProps) {
  const [local, setLocal] = useState({
    username: settings?.username || '',
    avatarColor: settings?.avatarColor || '#5865f2',
    autoConnect: settings?.autoConnect ?? true,
    showNotifications: settings?.showNotifications ?? true,
    minimizeToTray: settings?.minimizeToTray ?? true,
  });

  const upd = <K extends keyof typeof local>(k: K, v: typeof local[K]) => setLocal(p => ({ ...p, [k]: v }));

  const handleSave = () => {
    onSave(local);
    onClose();
  };

  return (
    <div className="fixed inset-0 bg-black/60 backdrop-blur-sm flex items-center justify-center z-50" onClick={onClose}>
      <div className="w-[540px] max-h-[80vh] bg-[#313338] rounded-lg shadow-2xl overflow-hidden flex" onClick={e => e.stopPropagation()}>
        {/* Sidebar */}
        <div className="w-[180px] bg-[#2b2d31] flex flex-col pt-6 px-2">
          <div className="text-[11px] font-bold uppercase text-gray-500 px-2 mb-1 tracking-wide">User Settings</div>
          <button className="w-full text-left px-2 py-1.5 rounded text-sm text-white bg-[#404249] flex items-center gap-2 mb-0.5">
            <User size={14} />My Account
          </button>
          <button className="w-full text-left px-2 py-1.5 rounded text-sm text-gray-400 hover:bg-[#35373c] hover:text-gray-200 flex items-center gap-2 mb-0.5">
            <MessageSquare size={14} />Chat
          </button>
          <button className="w-full text-left px-2 py-1.5 rounded text-sm text-gray-400 hover:bg-[#35373c] hover:text-gray-200 flex items-center gap-2 mb-0.5">
            <FolderOpen size={14} />File Sharing
          </button>
          <button className="w-full text-left px-2 py-1.5 rounded text-sm text-gray-400 hover:bg-[#35373c] hover:text-gray-200 flex items-center gap-2 mb-0.5">
            <Shield size={14} />NAT / Network
          </button>
          <div className="flex-1" />
          <button onClick={onClose} className="w-full text-left px-2 py-1.5 rounded text-sm text-red-400 hover:bg-red-500/10 flex items-center gap-2 mb-2">
            <X size={14} />Log Out
          </button>
        </div>

        {/* Content */}
        <div className="flex-1 flex flex-col overflow-hidden">
          <div className="h-14 px-6 flex items-center border-b border-[#1f2023] flex-shrink-0">
            <span className="text-white font-semibold text-lg">My Account</span>
          </div>
          <div className="flex-1 overflow-y-auto px-6 py-6 space-y-6">
            {/* Profile */}
            <section>
              <div className="text-[11px] font-bold uppercase text-gray-500 mb-3 tracking-wide">Profile</div>
              <div className="flex items-center gap-4 mb-4">
                <div className="relative">
                  <div
                    className="w-20 h-20 rounded-full flex items-center justify-center text-white text-2xl font-bold"
                    style={{ backgroundColor: local.avatarColor }}
                  >
                    {local.username.charAt(0).toUpperCase() || 'U'}
                  </div>
                </div>
                <div className="flex-1">
                  <label className="text-xs text-gray-400 mb-1 block">Display Name</label>
                  <input
                    type="text"
                    value={local.username}
                    onChange={e => upd('username', e.target.value)}
                    className="w-full px-3 py-2 rounded bg-[#1e1f22] border border-[#1f2023] text-white text-sm outline-none focus:border-[#5865f2] transition-colors"
                  />
                </div>
              </div>
              <div>
                <label className="text-xs text-gray-400 mb-2 block">Avatar Color</label>
                <div className="flex gap-2">
                  {AVATAR_COLORS.map(color => (
                    <button
                      key={color}
                      onClick={() => upd('avatarColor', color)}
                      className={`w-8 h-8 rounded-full transition-all ${local.avatarColor === color ? 'ring-2 ring-offset-2 ring-offset-[#313338] ring-white scale-110' : 'hover:scale-105'}`}
                      style={{ backgroundColor: color }}
                    />
                  ))}
                </div>
              </div>
            </section>

            {/* Network Info */}
            {networkInfo && (
              <section>
                <div className="text-[11px] font-bold uppercase text-gray-500 mb-3 tracking-wide flex items-center gap-2">
                  <Wifi size={12} />Network Info
                </div>
                <div className="bg-[#1e1f22] rounded-lg p-3 space-y-2">
                  <InfoRow label="Node ID" value={networkInfo.nodeId.slice(0, 16) + '...'} />
                  <InfoRow label="Virtual IP" value={networkInfo.virtualIp} />
                  <InfoRow label="Network" value={networkInfo.network || 'None'} />
                  <InfoRow label="Peers" value={String(networkInfo.peerCount)} />
                  <InfoRow label="DHT Nodes" value={String(networkInfo.dhtCount)} />
                </div>
              </section>
            )}

            {/* Toggles */}
            <section>
              <div className="text-[11px] font-bold uppercase text-gray-500 mb-3 tracking-wide">Preferences</div>
              <div className="space-y-2">
                <Toggle label="Auto-connect on startup" icon={<MapPin size={13} />} value={local.autoConnect} onChange={v => upd('autoConnect', v)} />
                <Toggle label="Show notifications" icon={<MessageSquare size={13} />} value={local.showNotifications} onChange={v => upd('showNotifications', v)} />
                <Toggle label="Minimize to tray" icon={<FolderOpen size={13} />} value={local.minimizeToTray} onChange={v => upd('minimizeToTray', v)} />
              </div>
            </section>
          </div>

          {/* Footer */}
          <div className="h-16 px-6 flex items-center justify-end border-t border-[#1f2023] flex-shrink-0 bg-[#2b2d31]">
            <button onClick={onClose} className="px-4 py-2 rounded text-sm text-white hover:underline mr-4">Cancel</button>
            <button onClick={handleSave} className="px-4 py-2 rounded bg-[#5865f2] hover:bg-[#4752c4] text-white text-sm font-medium transition-colors">Save Changes</button>
          </div>
        </div>
      </div>
    </div>
  );
}

function InfoRow({ label, value }: { label: string; value: string }) {
  return (
    <div className="flex items-center justify-between">
      <span className="text-xs text-gray-500">{label}</span>
      <span className="text-xs text-gray-300 font-mono">{value}</span>
    </div>
  );
}

function Toggle({ label, icon, value, onChange }: { label: string; icon: React.ReactNode; value: boolean; onChange: (v: boolean) => void }) {
  return (
    <div className="flex items-center justify-between py-2 px-3 rounded bg-[#1e1f22]">
      <div className="flex items-center gap-2 text-sm text-gray-300">{icon}{label}</div>
      <button onClick={() => onChange(!value)} className={`w-10 h-5 rounded-full transition-colors relative ${value ? 'bg-[#23a55a]' : 'bg-[#80848e]'}`}>
        <span className={`absolute top-0.5 w-4 h-4 rounded-full bg-white shadow transition-transform ${value ? 'translate-x-5' : 'translate-x-0.5'}`} />
      </button>
    </div>
  );
}
