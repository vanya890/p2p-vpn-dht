import { useEffect, useRef, memo, useMemo } from 'react';
import { Copy, Network, Clock, Send, FolderOpen, UserPlus, UserMinus } from 'lucide-react';

export interface ContextMenuItem {
  label: string;
  icon: React.ReactNode;
  onClick: () => void;
  danger?: boolean;
}

interface ContextMenuProps {
  x: number;
  y: number;
  items: ContextMenuItem[];
  onClose: () => void;
}

function ContextMenu({ x, y, items, onClose }: ContextMenuProps) {
  const ref = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const handler = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) onClose();
    };
    document.addEventListener('mousedown', handler);
    return () => document.removeEventListener('mousedown', handler);
  }, [onClose]);

  useEffect(() => {
    const handler = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    document.addEventListener('keydown', handler);
    return () => document.removeEventListener('keydown', handler);
  }, [onClose]);

  const adjustedX = useMemo(() => Math.min(x, window.innerWidth - 200), [x]);
  const adjustedY = useMemo(() => Math.min(y, window.innerHeight - items.length * 36 - 16), [y, items.length]);

  const renderedItems = useMemo(() => items.map((item, i) => (
    <button
      key={i}
      onClick={() => { item.onClick(); onClose(); }}
      className={`w-full flex items-center gap-2.5 px-3 py-1.5 text-sm transition-colors ${
        item.danger
          ? 'text-red-400 hover:bg-red-500/10'
          : 'text-gray-300 hover:bg-[#5865f2] hover:text-white'
      }`}
    >
      {item.icon}
      <span>{item.label}</span>
    </button>
  )), [items, onClose]);

  return (
    <div
      ref={ref}
      className="fixed z-[100] bg-[#111214] border border-[#1f2023] rounded-lg shadow-xl py-1.5 min-w-[180px] animate-in"
      style={{ left: adjustedX, top: adjustedY }}
    >
      {renderedItems}
    </div>
  );
}

export default memo(ContextMenu);

export function buildMemberMenu(
  peer: { id: string; name: string; virtualIp: string },
  opts: {
    isFriend: boolean;
    onCopyIp: () => void;
    onCopyNodeId: () => void;
    onPing: () => void;
    onSendDm: () => void;
    onSendFile: () => void;
    onToggleFriend: () => void;
  }
): ContextMenuItem[] {
  return [
    { label: 'Copy IP', icon: <Copy size={14} />, onClick: opts.onCopyIp },
    { label: 'Copy Node ID', icon: <Network size={14} />, onClick: opts.onCopyNodeId },
    { label: 'Ping', icon: <Clock size={14} />, onClick: opts.onPing },
    { label: 'Send DM', icon: <Send size={14} />, onClick: opts.onSendDm },
    { label: 'Send File', icon: <FolderOpen size={14} />, onClick: opts.onSendFile },
    { label: opts.isFriend ? 'Remove Friend' : 'Add Friend', icon: opts.isFriend ? <UserMinus size={14} /> : <UserPlus size={14} />, onClick: opts.onToggleFriend, danger: opts.isFriend },
  ];
}
