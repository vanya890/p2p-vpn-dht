import { useState, memo, useCallback } from 'react';
import { Plus, Globe, AlertCircle } from 'lucide-react';
import { Modal, Input, Button } from '../design-system';

interface Props {
  mode: 'create' | 'join';
  onClose: () => void;
  onCreate: (name: string, password: string, description: string) => void;
  onJoin: (name: string, password: string) => void;
}

function NetworkModal({ mode, onClose, onCreate, onJoin }: Props) {
  const [name, setName] = useState('');
  const [password, setPassword] = useState('');
  const [description, setDescription] = useState('');
  const [error, setError] = useState('');

  const handleSubmit = useCallback((e: React.FormEvent) => {
    e.preventDefault();
    if (!name.trim()) {
      setError('Network name is required');
      return;
    }
    setError('');
    if (mode === 'create') onCreate(name.trim(), password, description);
    else onJoin(name.trim(), password);
    onClose();
  }, [name, mode, onCreate, onJoin, onClose]);

  return (
    <Modal title={mode === 'create' ? 'Create New Network' : 'Join Network'} onClose={onClose} describedBy="network-modal-title">
      <div className="w-full max-w-md bg-[#313338] rounded-xl overflow-hidden" role="form" aria-labelledby="network-modal-title">
        <div className="px-6 py-5 space-y-4" id="network-modal-title">
          {mode === 'join' && (
            <div className="bg-[#5865f2]/10 border border-[#5865f2]/20 rounded-lg px-4 py-3 flex items-start gap-3" role="alert" aria-live="polite">
              <AlertCircle size={16} className="text-[#5865f2] flex-shrink-0 mt-0.5" />
              <div>
                <p className="text-xs text-[#5865f2] mb-1">Paste an invite code from a friend. Format:</p>
                <code className="bg-white/10 px-1.5 py-0.5 rounded text-[10px] font-mono text-[#5865f2]">P2PVPN:network:ip:port</code>
                <p className="text-[10px] text-gray-500 mt-1">Or just enter the IP:port of a peer on your local network.</p>
              </div>
            </div>
          )}
          <Input
            autoFocus
            label={mode === 'create' ? 'Network Name' : 'Invite Code or IP:port'}
            placeholder={mode === 'create' ? 'My Gaming Network' : 'P2PVPN:MyNetwork:192.168.1.5:9876'}
            value={name}
            onChange={(e) => setName(e.target.value)}
            error={error}
          />
          {mode === 'create' && (
            <>
              <Input
                label="Password (optional)"
                type="password"
                placeholder="Leave empty for open network"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
              />
              <Input
                label="Description (optional)"
                type="text"
                placeholder="Describe your network"
                value={description}
                onChange={(e) => setDescription(e.target.value)}
              />
            </>
          )}
        </div>
        <div className="h-16 px-6 flex items-center justify-end border-t border-[#1f2023] bg-[#2b2d31] rounded-b-xl gap-3" role="region" aria-label="Network form actions">
          <Button onClick={onClose} variant="secondary" aria-label="Cancel network operation">Cancel</Button>
          <Button onClick={handleSubmit} disabled={!name.trim() || !!error} variant="primary" aria-label={mode === 'create' ? 'Create network' : 'Join network'}>
            {mode === 'create' ? 'Create Network' : 'Join'}
          </Button>
        </div>
      </div>
    </Modal>
  );
}

export default memo(NetworkModal);
