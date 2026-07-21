import { LogEntry } from '../types';
import { Terminal, X } from 'lucide-react';
import { useEffect, useRef, memo, useMemo } from 'react';

interface Props { logs: LogEntry[]; onClear: () => void; }

const levelColor: Record<LogEntry['level'], string> = { debug: 'text-gray-500', info: 'text-blue-400', warn: 'text-amber-400', error: 'text-red-400' };
const levelText: Record<LogEntry['level'], string> = { debug: 'text-gray-500', info: 'text-blue-300', warn: 'text-amber-300', error: 'text-red-300' };

function pad2(n: number) { return n.toString().padStart(2, '0'); }
function fmt(d: Date) { return `${pad2(d.getHours())}:${pad2(d.getMinutes())}:${pad2(d.getSeconds())}`; }

function LogPanel({ logs, onClear }: Props) {
  const endRef = useRef<HTMLDivElement>(null);
  useEffect(() => { endRef.current?.scrollIntoView({ behavior: 'smooth' }); }, [logs.length]);

  const formattedLogs = useMemo(() => {
    if (!logs) return [];
    return logs.map(entry => (
      <div key={entry.id} className="flex items-start gap-2 leading-relaxed">
        <span className="text-gray-600 flex-shrink-0">{fmt(entry.timestamp)}</span>
        <span className={`flex-shrink-0 uppercase font-bold w-10 ${levelColor[entry.level]}`}>{entry.level}</span>
        {entry.source && <span className="flex-shrink-0 text-gray-600">[{entry.source}]</span>}
        <span className={levelText[entry.level]}>{entry.message}</span>
      </div>
    ));
  }, [logs]);

  return (
    <div className="bg-[#111520] border border-white/5 rounded-xl overflow-hidden flex flex-col h-56">
      <div className="px-4 py-2.5 border-b border-white/5 flex items-center justify-between flex-shrink-0">
        <div className="flex items-center gap-2"><Terminal size={12} className="text-green-400" /><span className="text-xs font-semibold text-gray-400 uppercase tracking-wider">System Log</span></div>
        <button onClick={onClear} className="p-0.5 rounded hover:bg-white/10 text-gray-600 hover:text-gray-400 transition-colors"><X size={12} /></button>
      </div>
      <div className="flex-1 overflow-y-auto px-4 py-2 font-mono text-[11px] space-y-0.5">
        {formattedLogs}
        <div ref={endRef} />
      </div>
    </div>
  );
}

export default memo(LogPanel);
