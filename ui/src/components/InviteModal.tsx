import { useState, memo, useCallback } from 'react';
import { Link, Copy, Check } from 'lucide-react';
import { Modal, Button } from '../design-system';

interface InviteModalProps {
  inviteCode: string | null;
  onClose: () => void;
}

function InviteModal({ inviteCode, onClose }: InviteModalProps) {
  const [copied, setCopied] = useState(false);

  const handleCopy = useCallback(async () => {
    if (inviteCode) {
      await navigator.clipboard.writeText(inviteCode);
      setCopied(true);
      setTimeout(() => setCopied(false), 2000);
    }
  }, [inviteCode]);

  return (
    <Modal title="Invite Friends" onClose={onClose} describedBy="invite-modal-title">
      <div className="w-[440px] bg-[#313338] rounded-xl overflow-hidden" role="dialog" aria-labelledby="invite-modal-title">
        <div className="px-6 py-5 space-y-4" id="invite-modal-title">
          <p className="text-xs text-gray-400" role="alert" aria-live="polite">
            Share this code to invite others to your network. They can join using this code.
          </p>
          <div className="flex items-center gap-2 bg-[#1e1f22] rounded-lg p-3" role="group" aria-label="Invite code">
            <input
              readOnly
              value={inviteCode || 'Generating...'}
              className="flex-1 bg-transparent text-sm text-gray-200 font-mono outline-none"
              aria-label="Invite code"
            />
            <Button
              onClick={handleCopy}
              disabled={!inviteCode}
              size="sm"
            >
              {copied ? <><Check size={12} />Copied</> : <><Copy size={12} />Copy</>}
            </Button>
          </div>
        </div>
        <div className="h-14 px-6 flex items-center justify-end border-t border-[#1f2023] bg-[#2b2d31] rounded-b-xl" role="region" aria-label="Invite modal actions">
          <Button onClick={onClose} variant="secondary" size="sm" aria-label="Close invite modal">Done</Button>
        </div>
      </div>
    </Modal>
  );
}

export default memo(InviteModal);
