import { useState, useCallback, useRef } from 'react';
import { useNetwork } from './contexts';
import { useVoice } from './contexts';
import { useToast } from './contexts';
import ServerSidebar from './components/ServerSidebar';
import ChannelSidebar from './components/ChannelSidebar';
import ChatArea from './components/ChatArea';
import MembersPanel from './components/MembersPanel';
import VoiceChatOverlay from './components/VoiceChatOverlay';
import SettingsModal from './components/SettingsModal';
import InviteModal from './components/InviteModal';
import NetworkModal from './components/NetworkModal';
import ActivityFeed, { type ActivityEntry } from './components/ActivityFeed';
import FileTransferBar from './components/FileTransferBar';
import ToastContainer from './hooks/useToast';
import { Mic } from 'lucide-react';
import { ANIMATION_KEYFRAMES } from './design-system/tokens';
import type { ChannelMessage } from './types';

const DEFAULT_CHANNEL = 'general';

export default function App() {
  const { networks, selectedNetwork, logs, settings, stats, addLog } = useNetwork();
  const { isOverlayOpen, openOverlay } = useVoice();
  const { toasts, addToast } = useToast();
  
  const [selectedChannel, setSelectedChannel] = useState(DEFAULT_CHANNEL);
  const [showSettings, setShowSettings] = useState(false);
  const [showInvite, setShowInvite] = useState(false);
  const [showCreateModal, setShowCreateModal] = useState(false);
  const [showJoinModal, setShowJoinModal] = useState(false);
  const [selectedDM, setSelectedDM] = useState<string | null>(null);
  const [dmPartnerName, setDmPartnerName] = useState('');
  const [dmMessages, setDmMessages] = useState<Record<string, ChannelMessage[]>>({});
  const [activityFeed, setActivityFeed] = useState<ActivityEntry[]>([]);
  const scrollPositions = useRef<Record<string, number>>({});

  const addActivity = useCallback((type: ActivityEntry['type'], message: string, data?: Record<string, string>) => {
    setActivityFeed(prev => [...prev, { id: Date.now().toString(), type, message, timestamp: new Date(), data }]);
  }, []);

  const currentNetwork = selectedNetwork?.name || 'My Network';
  const peers = stats ? [{ id: stats.nodeId, name: stats.nodeId?.slice(0, 8) || '', virtualIp: stats.virtualIp, status: 'connected' as const }] : [];
  const currentMessages = selectedDM
    ? dmMessages[selectedDM] || []
    : [];

  const username = settings?.username || stats?.nodeId?.slice(0, 8) || 'User';

  return (
    <div className={`h-screen flex overflow-hidden bg-[#313338] flex-col md:flex-row ${ANIMATION_KEYFRAMES.fadeInSlow}`}>
      <div className="md:w-[72px] flex-shrink-0 border-r border-[#1f2023] animate-in slide-in-from-left-4 duration-500">
        <ServerSidebar
          networks={networks.map(n => n.name)}
          selected={selectedNetwork?.name}
          onSelect={(name) => {
            const net = networks.find(n => n.name === name);
            if (net) setSelectedChannel(DEFAULT_CHANNEL);
            setSelectedDM(null);
          }}
          onCreate={() => setShowCreateModal(true)}
          onJoin={() => setShowJoinModal(true)}
        />
      </div>

      <div className="flex-1 flex flex-col md:flex-row overflow-hidden">
        <div className={`w-60 md:w-64 flex-shrink-0 border-r border-[#1f2023] ${ANIMATION_KEYFRAMES.slideInLeft}`}>
          <ChannelSidebar
            networkName={currentNetwork}
            channels={networks.flatMap(n => n.peers.map((p, i) => ({ id: p.id, name: `channel-${i}`, network: n.name, createdAt: n.createdAt, isDefault: i === 0 }))).concat([{ id: DEFAULT_CHANNEL, name: DEFAULT_CHANNEL, network: currentNetwork, createdAt: new Date(), isDefault: true }])}
            selectedChannel={selectedChannel}
            onSelectChannel={(name) => {
              setSelectedChannel(name);
              setSelectedDM(null);
            }}
            onCreateChannel={(name) => {
              addToast(`Channel "${name}" created`, 'success');
              setSelectedChannel(name);
              setSelectedDM(null);
            }}
            onDeleteChannel={(name) => {
              addToast(`Channel "${name}" deleted`, 'warning');
              if (selectedChannel === name) setSelectedChannel(DEFAULT_CHANNEL);
            }}
            dmConversations={[]}
            onSelectDM={(peerId, peerName) => {
              setSelectedDM(peerId);
              setDmPartnerName(peerName);
              setSelectedChannel(DEFAULT_CHANNEL);
            }}
            selectedDM={selectedDM}
            onOpenSettings={() => setShowSettings(true)}
            username={username}
            avatarColor={settings?.avatarColor || '#5865f2'}
            unreadCounts={{}}
            inviteCode=""
            onShowInvite={() => {}}
          />
        </div>

        <div className="flex-1 flex flex-col min-w-0 bg-[#313338]">
          <ChatArea
            channelName={selectedDM ? dmPartnerName : selectedChannel}
            memberCount={peers.length + 1}
            messages={currentMessages}
            onSendMessage={(text) => {
              if (selectedDM) {
                setDmMessages(prev => ({
                  ...prev,
                  [selectedDM]: [...(prev[selectedDM] || []), {
                    id: String(Date.now()),
                    channel: `dm-${selectedDM}`,
                    sender: stats?.nodeId || 'local',
                    senderName: username,
                    text,
                    timestamp: new Date(),
                    isDM: true,
                  }],
                }));
              } else {
                addToast(`Message sent to #${selectedChannel}`, 'success');
              }
            }}
            onFileShare={() => {}}
            onTyping={() => {}}
            onInvite={!selectedDM ? () => { setShowInvite(true); addToast('Invite code generated', 'info'); } : undefined}
            isDM={!!selectedDM}
            dmPartner={dmPartnerName}
            typingUsers={[]}
            username={username}
            scrollPositions={scrollPositions}
            scrollKey={selectedDM || selectedChannel}
          />
          <FileTransferBar transfers={[]} />
        </div>

        <div className={`w-60 md:w-64 flex-shrink-0 border-l border-[#1f2023] ${ANIMATION_KEYFRAMES.slideInRight}`}>
          <MembersPanel
            peers={peers}
            myName={username}
            myNodeId={stats?.nodeId || ''}
            myVirtualIp={stats?.virtualIp || ''}
            dhtDetail={null}
            friends={[]}
            onPing={() => {}}
            onSendDm={(peerId) => {
              const peer = peers.find(p => p.id === peerId);
              if (peer) {
                setSelectedDM(peer.id);
                setDmPartnerName(peer.name);
              }
            }}
            onSendFile={() => {}}
            onAddFriend={() => {}}
            onRemoveFriend={() => {}}
            onRefreshDHT={() => {}}
          />
        </div>
      </div>

      <div className="flex items-center gap-2 p-2 border-b border-white/5 bg-[#313338] animate-in fade-in duration-300">
        <button
          onClick={openOverlay}
          className="p-2 rounded hover:bg-[#35373c] hover:text-gray-200 transition-colors"
          title="Голосовой чат"
        >
          <Mic size={18} />
        </button>
      </div>
      <div className={ANIMATION_KEYFRAMES.slideInRight}>
        <ActivityFeed entries={activityFeed} />
      </div>

      {showSettings && (
        <SettingsModal
          settings={settings}
          networkInfo={stats ? {
            nodeId: stats.nodeId,
            virtualIp: stats.virtualIp,
            network: selectedNetwork?.name || '',
            peerCount: stats.uptime > 0 ? peers.length : 0,
            dhtCount: 0,
          } : null}
          onSave={() => {}}
          onClose={() => setShowSettings(false)}
        />
      )}

      {showInvite && (
        <InviteModal
          inviteCode=""
          onClose={() => setShowInvite(false)}
        />
      )}

      {showCreateModal && (
        <NetworkModal mode="create" onClose={() => setShowCreateModal(false)}
          onCreate={(name, _pw, _desc) => {
            setShowCreateModal(false);
            addToast(`Created network "${name}"`, 'success');
          }}
          onJoin={() => {}} />
      )}

      {showJoinModal && (
        <NetworkModal mode="join" onClose={() => setShowJoinModal(false)}
          onCreate={() => {}} onJoin={(code) => {
            setShowJoinModal(false);
            addToast('Joined network via invite', 'success');
          }} />
      )}
      <VoiceChatOverlay 
        peers={peers} 
        onClose={() => {}} 
        isOpen={isOverlayOpen} 
      />
      <ToastContainer toasts={toasts} />
    </div>
  );
}
