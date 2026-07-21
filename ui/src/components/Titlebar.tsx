import { Shield, Settings, Bell, Wifi, HelpCircle } from 'lucide-react';
import { AppSettings } from '../types';
import { memo } from 'react';

interface Props { settings: AppSettings; onOpenSettings: () => void; connectionCount: number; }

function Titlebar({ settings, onOpenSettings, connectionCount }: Props) {
  return (
    <div className="h-11 bg-[#131826] border-b border-white/5 flex items-center px-4 gap-3 flex-shrink-0 select-none">
      <div className="flex items-center gap-2">
        <div className="w-3 h-3 rounded-full bg-red-500/60 hover:bg-red-500 transition-colors cursor-pointer" />
        <div className="w-3 h-3 rounded-full bg-amber-500/60 hover:bg-amber-500 transition-colors cursor-pointer" />
        <div className="w-3 h-3 rounded-full bg-emerald-500/60 hover:bg-emerald-500 transition-colors cursor-pointer" />
      </div>
      <div className="flex-1 flex items-center justify-center">
        <div className="flex items-center gap-2 text-gray-400 text-xs">
          <Shield size={12} className="text-blue-400" />
          <span className="font-medium text-gray-300">P2P VPN</span>
          <span className="text-gray-600">—</span>
          <span>{settings.username}</span>
          <div className="flex items-center gap-1 bg-emerald-500/10 text-emerald-400 px-2 py-0.5 rounded-full text-[10px]">
            <Wifi size={9} />{connectionCount} connected
          </div>
        </div>
      </div>
      <div className="flex items-center gap-1">
        <button className="p-1.5 rounded text-gray-500 hover:text-gray-300 hover:bg-white/5 transition-colors"><Bell size={13} /></button>
        <button className="p-1.5 rounded text-gray-500 hover:text-gray-300 hover:bg-white/5 transition-colors"><HelpCircle size={13} /></button>
        <button onClick={onOpenSettings} className="p-1.5 rounded text-gray-500 hover:text-gray-300 hover:bg-white/5 transition-colors"><Settings size={13} /></button>
      </div>
    </div>
  );
}

export default memo(Titlebar);
