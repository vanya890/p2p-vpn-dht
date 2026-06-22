import { useState } from 'react';
import { Hash, Plus, ChevronDown, ChevronRight, Settings } from 'lucide-react';
import type { Channel } from '../types';

interface ChannelSidebarProps {
  networkName: string;
  channels: Channel[];
  selectedChannel: string;
  onSelectChannel: (name: string) => void;
  onCreateChannel: (name: string) => void;
}

export default function ChannelSidebar({ networkName, channels, selectedChannel, onSelectChannel, onCreateChannel }: ChannelSidebarProps) {
  const [collapsed, setCollapsed] = useState(false);
  const [creating, setCreating] = useState(false);
  const [newName, setNewName] = useState('');

  const handleCreate = () => {
    const trimmed = newName.trim().toLowerCase().replace(/\s+/g, '-');
    if (trimmed) {
      onCreateChannel(trimmed);
      setNewName('');
      setCreating(false);
    }
  };

  return (
    <div className="w-60 bg-[#2b2d31] flex flex-col flex-shrink-0">
      {/* Network header */}
      <div className="h-12 px-4 flex items-center justify-between border-b border-[#1f2023] shadow-sm cursor-pointer hover:bg-[#35373c] transition-colors">
        <span className="text-white font-semibold text-[15px] truncate">{networkName}</span>
        <ChevronDown size={16} className="text-gray-400" />
      </div>

      {/* Channel list */}
      <div className="flex-1 overflow-y-auto px-2 pt-4">
        {/* Text Channels section */}
        <div className="mb-1">
          <button
            onClick={() => setCollapsed(v => !v)}
            className="flex items-center gap-0.5 px-0.5 mb-1 w-full text-left group"
          >
            {collapsed ? (
              <ChevronRight size={10} className="text-gray-500" />
            ) : (
              <ChevronDown size={10} className="text-gray-500" />
            )}
            <span className="text-[11px] font-bold uppercase tracking-wide text-gray-500 group-hover:text-gray-400">
              Text Channels
            </span>
          </button>

          {!collapsed && channels.map(ch => (
            <button
              key={ch.id}
              onClick={() => onSelectChannel(ch.name)}
              className={`w-full flex items-center gap-1.5 px-2 py-1.5 rounded text-left transition-colors group ${
                selectedChannel === ch.name
                  ? 'bg-[#404249] text-white'
                  : 'text-gray-400 hover:bg-[#35373c] hover:text-gray-200'
              }`}
            >
              <Hash size={16} className={`flex-shrink-0 ${selectedChannel === ch.name ? 'text-gray-300' : 'text-gray-500'}`} />
              <span className="text-[15px] truncate">{ch.name}</span>
              <Settings
                size={14}
                className="ml-auto opacity-0 group-hover:opacity-100 text-gray-500 hover:text-gray-300 transition-opacity flex-shrink-0"
              />
            </button>
          ))}
        </div>

        {/* Create channel */}
        {creating ? (
          <div className="mt-2 px-1">
            <input
              autoFocus
              value={newName}
              onChange={e => setNewName(e.target.value)}
              onKeyDown={e => {
                if (e.key === 'Enter') handleCreate();
                if (e.key === 'Escape') { setCreating(false); setNewName(''); }
              }}
              onBlur={() => { if (!newName.trim()) setCreating(false); }}
              placeholder="channel-name"
              className="w-full px-2 py-1.5 rounded bg-[#1e1f22] border border-[#5865f2] text-sm text-white placeholder-gray-600 outline-none"
            />
          </div>
        ) : (
          <button
            onClick={() => setCreating(true)}
            className="w-full flex items-center gap-1.5 px-2 py-1.5 rounded text-gray-400 hover:bg-[#35373c] hover:text-gray-200 transition-colors mt-1"
          >
            <Plus size={16} className="text-gray-500" />
            <span className="text-[15px]">Create Channel</span>
          </button>
        )}
      </div>

      {/* User bar at bottom */}
      <div className="h-[52px] bg-[#232428] px-2 flex items-center gap-2">
        <div className="w-8 h-8 rounded-full bg-[#5865f2] flex items-center justify-center text-white text-xs font-bold">
          U
        </div>
        <div className="flex-1 min-w-0">
          <div className="text-sm text-white font-medium truncate">User</div>
          <div className="text-[11px] text-gray-400 truncate">Online</div>
        </div>
      </div>
    </div>
  );
}
