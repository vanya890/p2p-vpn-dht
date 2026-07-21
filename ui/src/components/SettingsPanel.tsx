import { AppSettings } from '../types';
import { Settings, X, Save, Plus, Trash2 } from 'lucide-react';
import { useState, memo, useCallback } from 'react';

interface Props { settings: AppSettings; onSave: (s: Partial<AppSettings>) => void; onClose: () => void; }

function SettingsPanel({ settings, onSave, onClose }: Props) {
  const [local, setLocal] = useState({ ...settings });
  const [nb, setNb] = useState('');
  const upd = useCallback(<K extends keyof AppSettings>(k: K, v: AppSettings[K]) => setLocal(p => ({ ...p, [k]: v })), [setLocal]);

  const handleSave = useCallback(() => {
    onSave(local);
    onClose();
  }, [local, onSave, onClose]);

  const handleAddNode = useCallback(() => {
    if (nb.trim()) {
      upd('dhtBootstrapNodes', [...local.dhtBootstrapNodes, nb.trim()]);
      setNb('');
    }
  }, [nb, upd, local.dhtBootstrapNodes]);

  const handleRemoveNode = useCallback((i: number) => {
    upd('dhtBootstrapNodes', local.dhtBootstrapNodes.filter((_, j) => j !== i));
  }, [upd, local.dhtBootstrapNodes]);

  return (
    <div className="fixed inset-0 bg-black/60 backdrop-blur-sm flex items-center justify-center z-50" onClick={onClose}>
      <div className="w-full max-w-lg bg-[#1a1f2e] border border-white/10 rounded-2xl shadow-2xl overflow-hidden max-h-[90vh] flex flex-col" onClick={e => e.stopPropagation()}>
        <div className="px-6 py-4 border-b border-white/5 flex items-center justify-between flex-shrink-0">
          <div className="flex items-center gap-2.5"><Settings size={16} className="text-blue-400" /><h3 className="text-base font-semibold text-white">Settings</h3></div>
          <button onClick={onClose} className="text-gray-500 hover:text-gray-300 p-1 rounded transition-colors"><X size={16} /></button>
        </div>
        <div className="flex-1 overflow-y-auto px-6 py-5 space-y-6">
          <Sec title="Profile"><Row label="Display Name"><input type="text" value={local.username} onChange={e => upd('username', e.target.value)} className="field-input" /></Row></Sec>
          <Sec title="Behavior">
            <Tog label="Start with Windows" value={local.startWithWindows} onChange={v => upd('startWithWindows', v)} />
            <Tog label="Auto-connect" value={local.autoConnect} onChange={v => upd('autoConnect', v)} />
            <Tog label="Minimize to tray" value={local.minimizeToTray} onChange={v => upd('minimizeToTray', v)} />
            <Tog label="Show notifications" value={local.showNotifications} onChange={v => upd('showNotifications', v)} />
          </Sec>
          <Sec title="Encryption">
            <Row label="Cipher">
              <select value={local.encryption} onChange={e => upd('encryption', e.target.value as AppSettings['encryption'])} className="field-input">
                <option value="AES-256">AES-256-GCM</option>
                <option value="ChaCha20">ChaCha20-Poly1305</option>
              </select>
            </Row>
          </Sec>
          <Sec title="Networking">
            <Row label="DHT Port"><input type="number" min={1024} max={65535} value={local.dhtPort} onChange={e => upd('dhtPort', Number(e.target.value))} className="field-input font-mono" /></Row>
            <Row label="VPN Port"><input type="number" min={1024} max={65535} value={local.vpnPort} onChange={e => upd('vpnPort', Number(e.target.value))} className="field-input font-mono" /></Row>
            <Row label="TAP Adapter"><input type="text" value={local.tapAdapterName} onChange={e => upd('tapAdapterName', e.target.value)} className="field-input font-mono" /></Row>
          </Sec>
          <Sec title="DHT Bootstrap Nodes">
            <div className="space-y-1.5 mb-2">
              {local.dhtBootstrapNodes.map((node, i) => (
                <div key={i} className="flex items-center gap-2">
                  <code className="flex-1 text-xs text-gray-300 bg-white/5 border border-white/10 rounded-lg px-3 py-2 font-mono">{node}</code>
                   <button onClick={() => handleRemoveNode(i)} className="p-1 rounded text-gray-500 hover:text-red-400 transition-colors"><Trash2 size={13} /></button>
                </div>
              ))}
            </div>
            <div className="flex gap-2">
               <input type="text" placeholder="host:port" value={nb} onChange={e => setNb(e.target.value)} onKeyDown={e => { if (e.key === 'Enter' && nb.trim()) { handleAddNode(); }}} className="flex-1 field-input font-mono" />
               <button onClick={handleAddNode} className="px-3 py-2 rounded-lg bg-white/5 border border-white/10 text-gray-300 hover:bg-white/10 transition-colors"><Plus size={14} /></button>
            </div>
          </Sec>
          <Sec title="Logging">
            <Row label="Log Level">
              <select value={local.logLevel} onChange={e => upd('logLevel', e.target.value as AppSettings['logLevel'])} className="field-input">
                <option value="debug">Debug</option>
                <option value="info">Info</option>
                <option value="warn">Warn</option>
                <option value="error">Error</option>
              </select>
            </Row>
          </Sec>
        </div>
        <div className="px-6 py-4 border-t border-white/5 flex justify-end gap-3 flex-shrink-0">
          <button onClick={onClose} className="px-4 py-2 rounded-lg bg-white/5 hover:bg-white/10 text-gray-300 text-sm font-medium transition-colors border border-white/10">Cancel</button>
          <button onClick={handleSave} className="flex items-center gap-2 px-4 py-2 rounded-lg bg-blue-600 hover:bg-blue-500 text-white text-sm font-medium transition-colors"><Save size={13} />Save Settings</button>
        </div>
      </div>
    </div>
  );
}

const Sec = memo(function Sec({ title, children }: { title: string; children: React.ReactNode }) {
  return <div><div className="text-[11px] uppercase tracking-widest text-gray-500 font-semibold mb-3">{title}</div><div className="space-y-3">{children}</div></div>;
});
const Row = memo(function Row({ label, children }: { label: string; children: React.ReactNode }) {
  return <div className="flex items-center gap-3"><label className="text-xs text-gray-400 w-40 flex-shrink-0">{label}</label><div className="flex-1">{children}</div></div>;
});
const Tog = memo(function Tog({ label, value, onChange }: { label: string; value: boolean; onChange: (v: boolean) => void }) {
  return (
    <div className="flex items-center justify-between">
      <span className="text-xs text-gray-300">{label}</span>
      <button onClick={() => onChange(!value)} className={`w-9 h-5 rounded-full transition-colors relative ${value ? 'bg-blue-500' : 'bg-gray-700'}`}>
        <span className={`absolute top-0.5 w-4 h-4 rounded-full bg-white shadow transition-transform ${value ? 'translate-x-4' : 'translate-x-0.5'}`} />
      </button>
    </div>
  );
});

export default memo(SettingsPanel);
  return <div><div className="text-[11px] uppercase tracking-widest text-gray-500 font-semibold mb-3">{title}</div><div className="space-y-3">{children}</div></div>;
}
function Row({ label, children }: { label: string; children: React.ReactNode }) {
  return <div className="flex items-center gap-3"><label className="text-xs text-gray-400 w-40 flex-shrink-0">{label}</label><div className="flex-1">{children}</div></div>;
}
function Tog({ label, value, onChange }: { label: string; value: boolean; onChange: (v: boolean) => void }) {
  return (
    <div className="flex items-center justify-between">
      <span className="text-xs text-gray-300">{label}</span>
      <button onClick={() => onChange(!value)} className={`w-9 h-5 rounded-full transition-colors relative ${value ? 'bg-blue-500' : 'bg-gray-700'}`}>
        <span className={`absolute top-0.5 w-4 h-4 rounded-full bg-white shadow transition-transform ${value ? 'translate-x-4' : 'translate-x-0.5'}`} />
      </button>
    </div>
  );
}
