import { useState, useMemo, useCallback, memo } from 'react';
import { Hash, Plus, ChevronDown, ChevronRight, Settings, Trash2, Headphones, Volume2, VolumeX, Mic, MicOff, X, Users, MessageCircle, UserPlus, Copy, Check } from 'lucide-react';
import type { Channel, DMConversation } from '../types';

interface ChannelSidebarProps {
  networkName: string;
  channels: Channel[];
  selectedChannel: string;
  onSelectChannel: (name: string) => void;
  onCreateChannel: (name: string) => void;
  onDeleteChannel: (name: string) => void;
  dmConversations: DMConversation[];
  onSelectDM: (peerId: string, peerName: string) => void;
  selectedDM: string | null;
  onOpenSettings: () => void;
  username: string;
  avatarColor: string;
  unreadCounts: Record<string, number>;
  inviteCode?: string | null;
  onShowInvite: () => void;
}

function ChannelSidebar({
  networkName, channels, selectedChannel, onSelectChannel, onCreateChannel, onDeleteChannel,
  dmConversations, onSelectDM, selectedDM, onOpenSettings, username, avatarColor, unreadCounts, inviteCode, onShowInvite,
}: ChannelSidebarProps) {
  const [channelsCollapsed, setChannelsCollapsed] = useState(false);
  const [dmCollapsed, setDmCollapsed] = useState(false);
  const [creating, setCreating] = useState(false);
  const [newName, setNewName] = useState('');
  const [channelMenu, setChannelMenu] = useState<string | null>(null);

  const handleCreate = useCallback(() => {
    const trimmed = newName.trim().toLowerCase().replace(/\s+/g, '-');
    if (trimmed) {
      onCreateChannel(trimmed);
      setNewName('');
      setCreating(false);
    }
  };

  const unreadCountsList = useMemo(() => Object.entries(unreadCounts), [unreadCounts]);

  const handleCreate = useCallback(() => {
    const trimmed = newName.trim().toLowerCase().replace(/\s+/g, '-');
    if (trimmed) {
      onCreateChannel(trimmed);
      setNewName('');
      setCreating(false);
    }
  }, [newName, onCreateChannel]);

  const filteredDMs = useMemo(() => {
    if (!dmConversations) return [];
    return dmConversations.filter(conv => conv.peerName.toLowerCase().includes(''));
  }, [dmConversations]);

  const filteredChannels = useMemo(() => {
    if (!channels) return [];
    return channels.filter(ch => ch.name.toLowerCase().includes(''));
  }, [channels]);

  return (
    <div className="w-60 bg-[#2b2d31] flex flex-col flex-shrink-0">
      {/* Network header */}
      <div className="h-12 px-4 flex items-center justify-between border-b border-[#1f2023] shadow-sm cursor-pointer hover:bg-[#35373c] transition-colors group">
        <span className="text-white font-semibold text-[15px] truncate">{networkName}</span>
        <div className="flex items-center gap-1.5">
          <button onClick={(e) => { e.stopPropagation(); onShowInvite(); }}
            className="text-[#23a55a] hover:text-[#1a9c4a] transition-colors p-1 rounded"
            title="Invite friends">
            <UserPlus size={16} />
          </button>
          <button
            onClick={e => { e.stopPropagation(); onOpenSettings(); }}
            className="text-gray-500 hover:text-gray-300 transition-colors opacity-0 group-hover:opacity-100"
          >
            <Settings size={16} />
          </button>
        </div>
      </div>

      {/* Channel list */}
      <div className="flex-1 overflow-y-auto px-2 pt-4">
        {/* DMs Section */}
        <div className="mb-1">
          <button
            onClick={() => setDmCollapsed(v => !v)}
            className="flex items-center gap-0.5 px-0.5 mb-1 w-full text-left group"
          >
            {dmCollapsed ? <ChevronRight size={10} className="text-gray-500" /> : <ChevronDown size={10} className="text-gray-500" />}
            <span className="text-[11px] font-bold uppercase tracking-wide text-gray-500 group-hover:text-gray-400">
              Direct Messages
            </span>
          </button>

          {!dmCollapsed && (
            <>
              {filteredDMs.length === 0 && (
                <div className="px-2 py-1.5 text-[12px] text-gray-600">No conversations</div>
              )}
              {filteredDMs.map(conv => (
                <button
                  key={conv.peerId}
                  onClick={() => onSelectDM(conv.peerId, conv.peerName)}
                  className={`w-full flex items-center gap-1.5 px-2 py-1.5 rounded text-left transition-colors ${
                    selectedDM === conv.peerId
                      ? 'bg-[#404249] text-white'
                      : 'text-gray-400 hover:bg-[#35373c] hover:text-gray-200'
                  }`}
                >
                  <div className="w-5 h-5 rounded-full bg-[#5865f2] flex items-center justify-center text-[9px] text-white font-bold flex-shrink-0">
                    {conv.peerName.charAt(0).toUpperCase()}
                  </div>
                  <span className="text-[14px] truncate">{conv.peerName}</span>
                  {conv.unreadCount > 0 && (
                    <span className="ml-auto bg-red-500 text-white text-[9px] font-bold rounded-full w-4 h-4 flex items-center justify-center flex-shrink-0">
                      {conv.unreadCount > 9 ? '9+' : conv.unreadCount}
                    </span>
                  )}
                </button>
              ))}
            </>
          )}
        </div>

        <div className="h-px bg-[#1f2023] mx-2 my-2" />

        {/* Text Channels section */}
        <div className="mb-1">
          <button
            onClick={() => setChannelsCollapsed(v => !v)}
            className="flex items-center gap-0.5 px-0.5 mb-1 w-full text-left group"
          >
            {channelsCollapsed ? <ChevronRight size={10} className="text-gray-500" /> : <ChevronDown size={10} className="text-gray-500" />}
            <span className="text-[11px] font-bold uppercase tracking-wide text-gray-500 group-hover:text-gray-400">
              Text Channels
            </span>
          </button>

          {!channelsCollapsed && filteredChannels.map(ch => (
            <div key={ch.id} className="relative">
              <button
                onClick={() => onSelectChannel(ch.name)}
                className={`w-full flex items-center gap-1.5 px-2 py-1.5 rounded text-left transition-colors group ${
                  selectedChannel === ch.name && !selectedDM
                    ? 'bg-[#404249] text-white'
                    : 'text-gray-400 hover:bg-[#35373c] hover:text-gray-200'
                }`}
              >
                <Hash size={16} className={`flex-shrink-0 ${selectedChannel === ch.name && !selectedDM ? 'text-gray-300' : 'text-gray-500'}`} />
                <span className="text-[15px] truncate">{ch.name}</span>
                {unreadCounts[ch.id] > 0 && selectedChannel !== ch.name && (
                  <span className="ml-auto bg-[#ed4245] text-white text-[10px] font-bold px-1.5 py-0.5 rounded-full min-w-[18px] text-center flex-shrink-0">
                    {unreadCounts[ch.id] > 99 ? '99+' : unreadCounts[ch.id]}
                  </span>
                )}
                {!ch.isDefault && (
                  <button
                    onClick={e => { e.stopPropagation(); setChannelMenu(channelMenu === ch.name ? null : ch.name); }}
                    className="ml-auto opacity-0 group-hover:opacity-100 text-gray-500 hover:text-gray-300 transition-opacity flex-shrink-0"
                  >
                    <Settings size={14} />
                  </button>
                )}
              </button>
              {channelMenu === ch.name && !ch.isDefault && (
                <div className="absolute right-0 top-full z-50 bg-[#111214] border border-[#1f2023] rounded-lg shadow-xl py-1.5 min-w-[140px]">
                  <button
                    onClick={() => { onDeleteChannel(ch.name); setChannelMenu(null); }}
                    className="w-full flex items-center gap-2 px-3 py-1.5 text-sm text-red-400 hover:bg-red-500/10 transition-colors"
                  >
                    <Trash2 size={14} />
                    <span>Delete</span>
                  </button>
                </div>
              )}
            </div>
          ))}
        </div>

        {/* Voice Channel */}
        <div className="mb-1 mt-2">
          <div className="flex items-center gap-0.5 px-0.5 mb-1">
            <ChevronDown size={10} className="text-gray-500" />
            <span className="text-[11px] font-bold uppercase tracking-wide text-gray-500">
              Voice Channels
            </span>
          </div>
          <button
            onClick={() => {
              const toast = document.createElement('div');
              toast.className = 'fixed bottom-4 left-1/2 -translate-x-1/2 bg-[#5865f2] text-white px-4 py-2 rounded-lg text-sm z-[200] shadow-xl';
              toast.textContent = 'Voice channels coming soon!';
              document.body.appendChild(toast);
              setTimeout(() => toast.remove(), 2000);
            }}
            className="w-full flex items-center gap-1.5 px-2 py-1.5 rounded text-left text-gray-400 hover:bg-[#35373c] hover:text-gray-200 transition-colors group"
          >
            <Volume2 size={16} className="text-gray-500 group-hover:text-[#23a55a]" />
            <span className="text-[15px]">General</span>
          </button>
          {/* Mute/Speaker controls placeholder */}
          <div className="flex items-center gap-2 px-2 py-1.5 text-gray-500 opacity-40">
            <MicOff size={12} />
            <VolumeX size={12} />
            <span className="text-[10px]">Muted</span>
          </div>
        </div>

        {/* Create channel */}
      <div className="relative">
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
              className="w-full px-2 py-1.5 rounded bg-[#1e1f22] border border-[#5865f2] text-sm text-white placeholder-gray-600 outline-none focus:ring-2 focus:ring-[#5865f2]/20"
              aria-label="New channel name"
            />
          </div>
        ) : (
          <button
            onClick={() => setCreating(true)}
            className="w-full flex items-center gap-1.5 px-2 py-1.5 rounded text-gray-400 hover:bg-[#35373c] hover:text-gray-200 transition-colors mt-1"
            aria-label="Create new channel"
          >
            <Plus size={16} className="text-gray-500" />
            <span className="text-[15px]">Create Channel</span>
          </button>
        )}
      </div>
      </div>

      {/* User bar at bottom */}
      <div className="h-[52px] bg-[#232428] px-2 flex items-center gap-2">
        <div
          className="w-8 h-8 rounded-full flex items-center justify-center text-white text-xs font-bold"
          style={{ backgroundColor: avatarColor }}
        >
          {username.charAt(0).toUpperCase() || 'U'}
        </div>
        <div className="flex-1 min-w-0">
          <div className="text-sm text-white font-medium truncate">{username || 'User'}</div>
          <div className="text-[11px] text-gray-400 truncate">Online</div>
        </div>
        <button onClick={onOpenSettings} className="text-gray-500 hover:text-gray-300 transition-colors">
          <Settings size={16} />
        </button>
      </div>
    </div>
  );
}

export default memo(ChannelSidebar);
