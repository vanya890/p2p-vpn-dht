import { useState } from 'react';
import { X, Link, Copy, Check } from 'lucide-react';

interface InviteModalProps {
  inviteCode: string | null;
  onClose: () => void;
}

export default function InviteModal({ inviteCode, onClose }: InviteModalProps) {
  const [copied, setCopied] = useState(false);

  const handleCopy = async () => {
    if (inviteCode) {
      await navigator.clipboard.writeText(inviteCode);
      setCopied(true);
      setTimeout(() => setCopied(false), 2000);
    }
  };

  return (
    <div className="fixed inset-0 bg-black/60 backdrop-blur-sm flex items-center justify-center z-50" onClick={onClose}>
      <div className="w-[440px] bg-[#313338] rounded-lg shadow-2xl overflow-hidden" onClick={e => e.stopPropagation()}>
        <div className="h-14 px-6 flex items-center justify-between border-b border-[#1f2023]">
          <div className="flex items-center gap-2">
            <Link size={16} className="text-gray-400" />
            <span className="text-white font-semibold">Invite Friends</span>
          </div>
          <button onClick={onClose} className="text-gray-400 hover:text-white transition-colors">
            <X size={18} />
          </button>
        </div>
        <div className="px-6 py-5">
          <p className="text-xs text-gray-400 mb-3">
            Share this code to invite others to your network. They can join using this code.
          </p>
          <div className="flex items-center gap-2 bg-[#1e1f22] rounded-lg p-3">
            <input
              readOnly
              value={inviteCode || 'Generating...'}
              className="flex-1 bg-transparent text-sm text-gray-200 font-mono outline-none"
            />
            <button
              onClick={handleCopy}
              disabled={!inviteCode}
              className="px-3 py-1.5 rounded bg-[#5865f2] hover:bg-[#4752c4] text-white text-xs font-medium transition-colors flex items-center gap-1.5 disabled:opacity-40"
            >
              {copied ? <><Check size={12} />Copied</> : <><Copy size={12} />Copy</>}
            </button>
          </div>
        </div>
        <div className="h-14 px-6 flex items-center justify-end border-t border-[#1f2023] bg-[#2b2d31]">
          <button onClick={onClose} className="px-4 py-2 rounded text-sm text-white hover:underline">Done</button>
        </div>
      </div>
    </div>
  );
}
