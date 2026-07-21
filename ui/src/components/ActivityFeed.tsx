import { useState, useEffect, useRef, memo, useMemo } from 'react';
import { Activity, UserPlus, UserMinus, Hash, Settings, MessageSquare, Clock } from 'lucide-react';
import { ANIMATION_KEYFRAMES } from '../design-system/tokens';

interface ActivityEntry {
  id: string;
  type: 'peer_connected' | 'peer_disconnected' | 'channel_created' | 'channel_deleted' | 'message' | 'role_changed';
  message: string;
  timestamp: Date;
  data?: Record<string, string>;
}

interface ActivityFeedProps {
  entries: ActivityEntry[];
}

function getActivityIcon(type: ActivityEntry['type']) {
  switch (type) {
    case 'peer_connected': return <UserPlus size={12} className="text-[#23a55a]" />;
    case 'peer_disconnected': return <UserMinus size={12} className="text-[#ed4245]" />;
    case 'channel_created': return <Hash size={12} className="text-[#5865f2]" />;
    case 'channel_deleted': return <Hash size={12} className="text-[#ed4245]" />;
    case 'message': return <MessageSquare size={12} className="text-gray-400" />;
    case 'role_changed': return <Settings size={12} className="text-[#f0b232]" />;
  }
}

function timeAgo(date: Date): string {
  const seconds = Math.floor((Date.now() - date.getTime()) / 1000);
  if (seconds < 60) return `${seconds}s ago`;
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `${minutes}m ago`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return `${hours}h ago`;
  return `${Math.floor(hours / 24)}d ago`;
}

function ActivityFeed({ entries }: ActivityFeedProps) {
  const bottomRef = useRef<HTMLDivElement>(null);
  const [expanded, setExpanded] = useState(true);

  const recentEntries = useMemo(() => {
    if (!entries) return [];
    return entries.slice(-20).reverse();
  }, [entries]);

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: 'smooth' });
  }, [entries.length]);

  return (
    <div className="bg-[#2b2d31] border-t border-[#1f2023]">
      <button onClick={() => setExpanded(!expanded)}
        className="w-full flex items-center gap-2 px-4 py-2 hover:bg-[#35373c] transition-colors">
        <Activity size={12} className="text-gray-500" />
        <span className="text-[11px] font-bold uppercase tracking-wide text-gray-500">
          Activity
        </span>
        <span className="text-[10px] bg-white/5 text-gray-500 px-1.5 py-0.5 rounded">{entries.length}</span>
        <Clock size={10} className="ml-auto text-gray-600" />
      </button>
      {expanded && (
        <div className="max-h-[200px] overflow-y-auto px-4 pb-2">
          {entries.length === 0 ? (
            <div className="text-[11px] text-gray-600 py-2 text-center animate-in fade-in duration-300">No recent activity</div>
          ) : (
            recentEntries.map((entry, index) => (
              <div key={entry.id} className={`flex items-start gap-2 py-1.5 border-b border-[#1f2023] last:border-0 ${ANIMATION_KEYFRAMES.popIn}`} style={{ animationDelay: `${index * 30}ms` }}>
                <div className="mt-0.5 flex-shrink-0">{getActivityIcon(entry.type)}</div>
                <div className="min-w-0 flex-1">
                  <p className="text-[11px] text-gray-400 leading-tight">{entry.message}</p>
                  <p className="text-[10px] text-gray-600 mt-0.5">{timeAgo(entry.timestamp)}</p>
                </div>
              </div>
            ))
          )}
          <div ref={bottomRef} />
        </div>
      )}
    </div>
  );
}

export default memo(ActivityFeed);

export type { ActivityEntry };
