import { DHTNode } from '../types';
import { Activity, RefreshCw } from 'lucide-react';
import { useState, useEffect, memo, useMemo } from 'react';

interface Props { nodes: DHTNode[]; }

function timeAgo(date: Date): string {
  const ms = Date.now() - date.getTime();
  if (ms < 5000) return 'just now';
  if (ms < 60000) return `${Math.floor(ms / 1000)}s ago`;
  return `${Math.floor(ms / 60000)}m ago`;
}

function DHTPanel({ nodes: initialNodes }: Props) {
  const [nodes, setNodes] = useState<DHTNode[]>(initialNodes);
  const [refreshing, setRefreshing] = useState(false);
  
  useEffect(() => {
    const interval = setInterval(() => setNodes(prev => prev.map(n => ({ ...n, lastSeen: new Date(n.lastSeen.getTime() + 1000) }))), 1000);
    return () => clearInterval(interval);
  }, []);

  const formattedNodes = useMemo(() => {
    if (!nodes) return [];
    return nodes.map(node => (
      <div key={node.nodeId} className="flex items-center gap-3 px-4 py-2 hover:bg-white/[0.03] transition-colors">
        <div className="w-1.5 h-1.5 rounded-full bg-emerald-400 flex-shrink-0" />
        <code className="text-[11px] text-gray-400 font-mono flex-1 truncate">{node.nodeId.slice(0, 8)}…</code>
        <code className="text-[11px] text-blue-300 font-mono">{node.ip}:{node.port}</code>
        <span className="text-[10px] text-gray-600 w-16 text-right">{timeAgo(node.lastSeen)}</span>
      </div>
    ));
  }, [nodes]);

  return (
    <div className="bg-[#1e2435] border border-white/5 rounded-xl overflow-hidden" role="region" aria-label="DHT routing table">
      <div className="px-4 py-3 border-b border-white/5 flex items-center justify-between" id="dht-table-title">
        <div className="flex items-center gap-2">
          <Activity size={13} className="text-blue-400" />
          <span className="text-xs font-semibold text-gray-300 uppercase tracking-wider" aria-label="DHT routing table">DHT Routing Table</span>
          <span className="text-[10px] bg-blue-500/20 text-blue-300 px-1.5 py-0.5 rounded-full" role="status" aria-live="polite">{nodes.length} nodes</span>
        </div>
        <button onClick={() => { setRefreshing(true); setTimeout(() => setRefreshing(false), 1200); }} className="p-1 rounded hover:bg-white/10 text-gray-500 hover:text-gray-300 transition-colors" aria-label="Refresh DHT table" aria-busy={refreshing}>
          <RefreshCw size={12} className={refreshing ? 'animate-spin' : ''} />
        </button>
      </div>
      <div className="divide-y divide-white/5">
        {formattedNodes}
      </div>
    </div>
  );
}

export default memo(DHTPanel);
