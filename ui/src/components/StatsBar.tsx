import { TunnelStats } from '../types';
import { ArrowUp, ArrowDown, Cpu, Zap } from 'lucide-react';
import { memo, useMemo } from 'react';

interface Props { stats: TunnelStats; }

function fmt(b: number) { if (b < 1048576) return `${(b/1024).toFixed(1)} KB`; return `${(b/1048576).toFixed(1)} MB`; }

function StatsBar({ stats }: Props) {
  const statsData = useMemo(() => {
    const up = stats.uptime > 0 ? Math.round(stats.bytesSent / stats.uptime) : 0;
    const down = stats.uptime > 0 ? Math.round(stats.bytesReceived / stats.uptime) : 0;
    return [
      {icon:<ArrowUp size={11} className="text-blue-400"/>,label:'Upload',value:`${fmt(up)}/s`,sub:fmt(stats.bytesSent),color:'text-blue-300'},
      {icon:<ArrowDown size={11} className="text-emerald-400"/>,label:'Download',value:`${fmt(down)}/s`,sub:fmt(stats.bytesReceived),color:'text-emerald-300'},
      {icon:<Zap size={11} className="text-amber-400"/>,label:'Packets',value:stats.packetsSent.toLocaleString(),sub:`${stats.packetsReceived.toLocaleString()} rx`,color:'text-amber-300'},
      {icon:<Cpu size={11} className="text-gray-400"/>,label:'Protocol',value:'UDP / DHT',sub:'NAT Traversal',color:'text-gray-300'},
    ];
  }, [stats]);

  return (
    <div className="flex items-center gap-4 px-6 py-3 bg-[#161b28] border-t border-white/5">
      {statsData.map((s, i) => (
        <>
          {i > 0 && <div key={`sep-${i}`} className="w-px h-6 bg-white/5" />}
          <div key={i} className="flex items-center gap-2">
            {s.icon}
            <div>
              <div className="flex items-center gap-1">
                <span className="text-[10px] text-gray-500">{s.label}</span>
                <span className={`text-xs font-mono font-medium ${s.color}`}>{s.value}</span>
              </div>
              <div className="text-[10px] text-gray-600 font-mono">{s.sub}</div>
            </div>
          </div>
        </>
      ))}
    </div>
  );
}

export default memo(StatsBar);
