import { useState, useCallback, useMemo, memo } from 'react';
import { ChevronDown, ChevronRight, Activity, Globe, Server, Users, Timer, ArrowUp, ArrowDown } from 'lucide-react';
import { Spinner } from '../design-system';
import { ANIMATION_DURATION, ANIMATION_CLASSES, ANIMATION_KEYFRAMES } from '../design-system/tokens';
import type { Peer, DHTDetail, Friend } from '../types';
import ContextMenu, { buildMemberMenu } from './ContextMenu';

interface MembersPanelProps {
  peers: Peer[];
  myName: string;
  myNodeId: string;
  myVirtualIp: string;
  dhtDetail: DHTDetail | null;
  friends: Friend[];
  onPing: (ip: string) => void;
  onSendDm: (peerId: string) => void;
  onSendFile: (peerId: string) => void;
  onAddFriend: (peerId: string) => void;
  onRemoveFriend: (peerId: string) => void;
  onRefreshDHT: () => void;
}

function getAvatarColor(name: string) {
  const colors = ['#5865f2', '#eb459e', '#fee75c', '#57f287', '#ed4245', '#f47b67', '#e9a040'];
  let hash = 0;
  for (let i = 0; i < name.length; i++) hash = name.charCodeAt(i) + ((hash << 5) - hash);
  return colors[Math.abs(hash) % colors.length];
}

function StatusDot({ status }: { status: string }) {
  const color = status === 'connected' ? '#23a55a' : status === 'connecting' ? '#f0b232' : '#80848e';
  const pulseClass = status === 'connecting' ? 'animate-pulse' : '';
  return (
    <div className={`absolute -bottom-0.5 -right-0.5 w-3.5 h-3.5 rounded-full border-[2.5px] border-[#2b2d31] ${pulseClass}`} style={{ backgroundColor: color }} />
  );
}

function formatUptime(seconds: number): string {
  const h = Math.floor(seconds / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  const s = Math.floor(seconds % 60);
  if (h > 0) return `${h}h ${m}m`;
  if (m > 0) return `${m}m ${s}s`;
  return `${s}s`;
}

function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  if (bytes < 1024 * 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  return `${(bytes / (1024 * 1024 * 1024)).toFixed(1)} GB`;
}

function MembersPanel({ peers, myName, myNodeId, myVirtualIp, dhtDetail, friends, onPing, onSendDm, onSendFile, onAddFriend, onRemoveFriend, onRefreshDHT }: MembersPanelProps) {
  const [contextMenu, setContextMenu] = useState<{ x: number; y: number; peer: Peer } | null>(null);
  const [dhtCollapsed, setDhtCollapsed] = useState(false);
  const [showFriendsOnly, setShowFriendsOnly] = useState(false);

  const friendIds = useMemo(() => new Set(friends.map(f => f.peerId)), [friends]);

  const allMembers = useMemo(() => [
    { id: myNodeId, name: myName, virtualIp: myVirtualIp, status: 'connected' as const, isOwner: true },
    ...peers,
  ], [myNodeId, myName, myVirtualIp, peers]);

  const online = useMemo(() => allMembers.filter(p => p.status === 'connected'), [allMembers]);
  const offline = useMemo(() => allMembers.filter(p => p.status !== 'connected'), [allMembers]);

  const displayOnline = useMemo(() => showFriendsOnly ? online.filter(p => p.isOwner || friendIds.has(p.id)) : online, [showFriendsOnly, online, friendIds]);
  const displayOffline = useMemo(() => showFriendsOnly ? offline.filter(p => friendIds.has(p.id)) : offline, [showFriendsOnly, offline, friendIds]);

  const handleContextMenu = useCallback((e: React.MouseEvent, peer: Peer) => {
    e.preventDefault();
    setContextMenu({ x: e.clientX, y: e.clientY, peer });
  }, [setContextMenu]);

  const renderMember = useCallback((peer: Peer) => (
    <div
      key={peer.id}
      onContextMenu={e => handleContextMenu(e, peer)}
      className="flex items-center gap-3 px-2 py-1.5 mx-2 rounded hover:bg-[#35373c] cursor-pointer transition-colors group"
    >
      <div className="relative flex-shrink-0">
        <div
          className="w-8 h-8 rounded-full flex items-center justify-center text-white text-xs font-bold"
          style={{ backgroundColor: getAvatarColor(peer.name) }}
        >
          {peer.name.charAt(0).toUpperCase()}
        </div>
        <StatusDot status={peer.status} />
      </div>
      <div className="min-w-0 flex-1">
        <div className="text-sm truncate relative">
          <span className={`${peer.isOwner ? 'text-[#5865f2]' : 'text-gray-300'} ${peer.status !== 'connected' ? 'opacity-40' : ''}`}>
            {peer.name}
            {peer.isOwner && <span className="ml-1 text-[9px] bg-[#5865f2]/20 text-[#5865f2] px-1 rounded">YOU</span>}
          </span>
          <span className="absolute left-0 -top-7 bg-[#111214] text-[10px] text-gray-400 px-2 py-1 rounded border border-[#1f2023] whitespace-nowrap opacity-0 group-hover:opacity-100 pointer-events-none transition-opacity duration-[${ANIMATION_DURATION.normal}] font-mono">
            {peer.virtualIp}
            {peer.latency !== undefined && peer.latency > 0 && (
              <span className="ml-2">
                {peer.latency < 30 ? <span className="text-[#23a55a]">{peer.latency}ms</span> :
                 peer.latency < 80 ? <span className="text-[#f0b232]">{peer.latency}ms</span> :
                 <span className="text-[#ed4245]">{peer.latency}ms</span>}
                {peer.packetLoss !== undefined && peer.packetLoss > 0 && (
                  <span className="text-[#ed4245] ml-1">↓{peer.packetLoss}%</span>
                )}
              </span>
            )}
          </span>
        </div>
      </div>
      {friendIds.has(peer.id) && <span className="text-[9px] text-[#5865f2]">★</span>}
    </div>
  ), [handleContextMenu, friendIds]);

  return (
    <div className="w-60 bg-[#2b2d31] flex-shrink-0 flex flex-col overflow-y-auto" role="region" aria-label="Members list" aria-labelledby="members-panel-title">
      {/* Friends toggle */}
      <div className="px-4 pt-4 pb-1 flex items-center justify-between" id="members-panel-title">
        <span className="text-[11px] font-bold uppercase tracking-wide text-gray-500">
          {showFriendsOnly ? 'Friends' : 'Online'} — {showFriendsOnly ? displayOnline.length + displayOffline.length : online.length}
        </span>
        <button
          onClick={() => setShowFriendsOnly(v => !v)}
          className={`text-[10px] px-1.5 py-0.5 rounded transition-colors ${showFriendsOnly ? 'bg-[#5865f2]/20 text-[#5865f2]' : 'text-gray-500 hover:text-gray-400'}`}
          aria-label="Toggle friends filter"
        >
          {showFriendsOnly ? 'All' : 'Friends'}
        </button>
      </div>

        {peers.length === 0 ? (
          <div className="flex items-center justify-center h-48" role="status" aria-live="polite" aria-label="Loading members">
            <div className="flex flex-col items-center gap-2 animate-in fade-in duration-300">
              <Spinner size="sm" />
              <span className="text-[10px] text-gray-500">Loading members...</span>
            </div>
          </div>
      ) : (
        <div role="list" aria-label="Online members">
          {displayOnline.map((peer, index) => (
            <div key={peer.id} className={ANIMATION_KEYFRAMES.slideInRight} style={{ animationDelay: `${index * 50}ms` }}>
              {renderMember(peer)}
            </div>
          ))}
        </div>
      )}

      {displayOffline.length > 0 && (
        <>
          <div className="px-4 pt-4 pb-1" role="region" aria-label="Offline members">
            <span className="text-[11px] font-bold uppercase tracking-wide text-gray-500">
              Offline — {displayOffline.length}
            </span>
          </div>
          <div role="list" aria-label="Offline members">
            {displayOffline.map((peer, index) => (
              <div key={peer.id} className={ANIMATION_KEYFRAMES.slideInRight} style={{ animationDelay: `${index * 50}ms` }}>
                {renderMember(peer)}
              </div>
            ))}
          </div>
        </>
      )}

      {/* DHT Panel */}
      <div className="mt-auto border-t border-[#1f2023]" role="region" aria-label="Network information">
        <button
          onClick={() => setDhtCollapsed(v => !v)}
          className="w-full flex items-center gap-1.5 px-4 py-2 hover:bg-[#35373c] transition-colors"
          aria-expanded={!dhtCollapsed}
          aria-controls="dht-info"
        >
          {dhtCollapsed ? <ChevronRight size={10} className="text-gray-500" /> : <ChevronDown size={10} className="text-gray-500" />}
          <Activity size={12} className="text-[#5865f2]" />
          <span className="text-[11px] font-bold uppercase tracking-wide text-gray-500">Network Info</span>
        </button>

        {!dhtCollapsed && (
          <div className="px-4 pb-3 space-y-1.5" id="dht-info" role="region" aria-label="DHT information">
            {dhtDetail ? (
              <>
                <DHTRow icon={<Activity size={11} />} label="Node ID" value={dhtDetail.nodeId.slice(0, 12) + '...'} />
                <DHTRow icon={<Globe size={11} />} label="Virtual IP" value={dhtDetail.virtualIp} />
                <DHTRow icon={<Server size={11} />} label="Network" value={dhtDetail.network || 'None'} />
                <DHTRow icon={<Users size={11} />} label="Peers" value={String(dhtDetail.peerCount)} />
                <DHTRow icon={<Activity size={11} />} label="DHT" value={String(dhtDetail.dhtCount)} />
                <DHTRow icon={<Timer size={11} />} label="Uptime" value={formatUptime(dhtDetail.uptime)} />
                <DHTRow icon={<ArrowUp size={11} />} label="Sent" value={formatBytes(dhtDetail.bytesSent)} />
                <DHTRow icon={<ArrowDown size={11} />} label="Received" value={formatBytes(dhtDetail.bytesReceived)} />
              </>
            ) : (
              <p className="text-[11px] text-gray-600">No DHT data</p>
            )}
            <button
              onClick={onRefreshDHT}
              className="w-full text-center text-[10px] text-gray-500 hover:text-[#5865f2] transition-colors py-1"
            >
              Refresh
            </button>
          </div>
        )}
      </div>

      {contextMenu && (
        <ContextMenu
          x={contextMenu.x}
          y={contextMenu.y}
          items={buildMemberMenu(
            { id: contextMenu.peer.id, name: contextMenu.peer.name, virtualIp: contextMenu.peer.virtualIp },
            {
              isFriend: friendIds.has(contextMenu.peer.id),
              onCopyIp: () => navigator.clipboard.writeText(contextMenu.peer.virtualIp),
              onCopyNodeId: () => navigator.clipboard.writeText(contextMenu.peer.id),
              onPing: () => onPing(contextMenu.peer.virtualIp),
              onSendDm: () => onSendDm(contextMenu.peer.id),
              onSendFile: () => onSendFile(contextMenu.peer.id),
              onToggleFriend: () => friendIds.has(contextMenu.peer.id) ? onRemoveFriend(contextMenu.peer.id) : onAddFriend(contextMenu.peer.id),
            }
          )}
          onClose={() => setContextMenu(null)}
        />
      )}
    </div>
  );
}

const DHTRow = memo(function DHTRow({ icon, label, value }: { icon: React.ReactNode; label: string; value: string }) {
  return (
    <div className="flex items-center justify-between">
      <div className="flex items-center gap-1.5 text-gray-500">{icon}<span className="text-[10px]">{label}</span></div>
      <span className="text-[10px] text-gray-400 font-mono">{value}</span>
    </div>
  );
});

export default memo(MembersPanel);
