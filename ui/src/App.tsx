import { useState, useEffect, useCallback, useRef } from 'react';
import { useBackend, backendPeersToFrontend } from './hooks/useBackend';
import ServerSidebar from './components/ServerSidebar';
import ChannelSidebar from './components/ChannelSidebar';
import ChatArea from './components/ChatArea';
import MembersPanel from './components/MembersPanel';
import VoiceChatOverlay from './components/VoiceChatOverlay';
import SettingsModal from './components/SettingsModal';
import InviteModal from './components/InviteModal';
import NetworkModal from './components/NetworkModal';
import ActivityFeed, { type ActivityEntry } from './components/ActivityFeed';
import FileTransferBar, { type TransferInfo } from './components/FileTransferBar';
import ToastContainer, { useToast } from './hooks/useToast';
import { Mic } from 'lucide-react';
import type { Channel, ChannelMessage, DMConversation } from './types';

const DEFAULT_CHANNEL = 'general';

export default function App() {
  const { toasts, addToast } = useToast();
  const backend = useBackend();
  const [selectedNetwork, setSelectedNetwork] = useState('');
  const [selectedChannel, setSelectedChannel] = useState(DEFAULT_CHANNEL);
  const [localChannels, setLocalChannels] = useState<Channel[]>([
    { id: 'general', name: 'general', network: '', createdAt: new Date(), isDefault: true },
  ]);
  const [localMessages, setLocalMessages] = useState<ChannelMessage[]>([]);
  const [showSettings, setShowSettings] = useState(false);
  const [showInvite, setShowInvite] = useState(false);
  const [showCreateModal, setShowCreateModal] = useState(false);
  const [showJoinModal, setShowJoinModal] = useState(false);
  const [showVoiceChat, setShowVoiceChat] = useState(false);
  const [selectedDM, setSelectedDM] = useState<string | null>(null);
  const [dmPartnerName, setDmPartnerName] = useState('');
  const [dmMessages, setDmMessages] = useState<Record<string, ChannelMessage[]>>({});
  const [activityFeed, setActivityFeed] = useState<ActivityEntry[]>([]);
  const [transfers, setTransfers] = useState<TransferInfo[]>([]);
  const scrollPositions = useRef<Record<string, number>>({});

  const addActivity = useCallback((type: ActivityEntry['type'], message: string, data?: Record<string, string>) => {
    setActivityFeed(prev => [...prev, { id: Date.now().toString(), type, message, timestamp: new Date(), data }]);
  }, []);

  const peers = backendPeersToFrontend(backend.peers);
  const networks = backend.connected ? backend.knownNetworks : [];
  const currentNetwork = selectedNetwork || (networks.length > 0 ? networks[0] : 'My Network');

  // Sync channels from backend
  useEffect(() => {
    if (backend.channels.length > 0) {
      setLocalChannels(backend.channels);
    }
  }, [backend.channels]);

  // Sync messages from backend
  useEffect(() => {
    if (backend.messages.length > 0) {
      setLocalMessages(prev => {
        const newMsgs = backend.messages.filter(
          m => !prev.find(p => p.id === m.id)
        );
        if (newMsgs.length === 0) return prev;
        return [...prev, ...newMsgs];
      });
    }
  }, [backend.messages]);

  // Ensure general channel exists
  useEffect(() => {
    if (!localChannels.find(c => c.name === DEFAULT_CHANNEL)) {
      setLocalChannels(prev => [
        { id: DEFAULT_CHANNEL, name: DEFAULT_CHANNEL, network: currentNetwork, createdAt: new Date(), isDefault: true },
        ...prev,
      ]);
    }
  }, [localChannels, currentNetwork]);

  // Auto-select first network
  useEffect(() => {
    if (networks.length > 0 && !selectedNetwork) {
      setSelectedNetwork(networks[0]);
    }
  }, [networks, selectedNetwork]);

  // Fetch channels when network changes
  useEffect(() => {
    if (backend.connected) {
      backend.getChannels();
      backend.getDHTDetail();
      backend.getDMConversations();
      backend.getFriends();
    }
  }, [backend.connected, currentNetwork]);

  // Populate activity feed from backend logs
  useEffect(() => {
    if (backend.logs.length > 0) {
      const latest = backend.logs[0];
      if (latest.source === 'VPN') {
        const type: ActivityEntry['type'] = latest.level === 'info' ? 'peer_connected' : 'peer_disconnected';
        addActivity(type, latest.message);
      } else if (latest.source === 'DHT') {
        addActivity('channel_created', latest.message);
      }
    }
  }, [backend.logs.length]);

  const handleSelectNetwork = useCallback((name: string) => {
    setSelectedNetwork(name);
    setSelectedChannel(DEFAULT_CHANNEL);
    setSelectedDM(null);
    if (backend.connected) {
      backend.getChannels();
    }
  }, [backend]);

  const handleSelectChannel = useCallback((name: string) => {
    setSelectedChannel(name);
    setSelectedDM(null);
    if (backend.connected) {
      backend.getMessages(name);
    }
  }, [backend]);

  const handleCreateChannel = useCallback((name: string) => {
    if (backend.connected) {
      backend.createChannel(name);
    }
    const newCh: Channel = { id: name, name, network: currentNetwork, createdAt: new Date() };
    setLocalChannels(prev => {
      if (prev.find(c => c.name === name)) return prev;
      return [...prev, newCh];
    });
    setSelectedChannel(name);
    setSelectedDM(null);
  }, [backend, currentNetwork]);

  const handleDeleteChannel = useCallback((name: string) => {
    if (backend.connected) {
      backend.deleteChannel(name);
    }
    setLocalChannels(prev => prev.filter(c => c.name !== name));
    if (selectedChannel === name) {
      setSelectedChannel(DEFAULT_CHANNEL);
    }
  }, [backend, selectedChannel]);

  const handleSendMessage = useCallback((text: string) => {
    if (selectedDM) {
      const msg: ChannelMessage = {
        id: String(Date.now()),
        channel: `dm-${selectedDM}`,
        sender: backend.status?.nodeId || 'local',
        senderName: backend.settings?.username || 'User',
        text,
        timestamp: new Date(),
        isDM: true,
      };
      setDmMessages(prev => ({
        ...prev,
        [selectedDM]: [...(prev[selectedDM] || []), msg],
      }));
      if (backend.connected) {
        backend.sendDM(selectedDM, text);
      }
    } else {
      const msg: ChannelMessage = {
        id: String(Date.now()),
        channel: selectedChannel,
        sender: backend.status?.nodeId || 'local',
        senderName: backend.settings?.username || backend.status?.nodeId?.slice(0, 8) || 'User',
        text,
        timestamp: new Date(),
      };
      setLocalMessages(prev => [...prev, msg]);
      if (backend.connected) {
        backend.sendMessage(selectedChannel, text);
      }
    }
  }, [backend, selectedChannel, selectedDM]);

  const handleSelectDM = useCallback((peerId: string, peerName: string) => {
    setSelectedDM(peerId);
    setDmPartnerName(peerName);
    setSelectedChannel(DEFAULT_CHANNEL);
    if (backend.connected) {
      backend.getDM(peerId);
    }
  }, [backend]);

  const handleFileShare = useCallback((file: File) => {
    if (backend.connected) {
      backend.shareFile(file.name);
    }
  }, [backend]);

  const handleTyping = useCallback(() => {
    if (backend.connected && !selectedDM) {
      backend.sendTyping(selectedChannel);
    }
  }, [backend, selectedChannel, selectedDM]);

  const handleCreateNetwork = useCallback((name: string) => {
    if (backend.connected) backend.createNetworkBackend(name);
    setLocalChannels(prev => prev.length > 0 ? prev : [{ id: 'general', name: 'general', network: name, createdAt: new Date(), isDefault: true }]);
    setSelectedNetwork(name);
    setShowCreateModal(false);
    backend.generateInvite();
    setShowInvite(true);
    addActivity('channel_created', `Network "${name}" created`);
    addToast(`Created network "${name}"`, 'success');
  }, [backend, addActivity, addToast]);

  const handleJoinNetwork = useCallback((code: string) => {
    if (backend.connected) {
      backend.importInvite(code);
      addActivity('peer_connected', `Connecting via invite code...`);
    }
    setShowJoinModal(false);
  }, [backend, addActivity]);

  const handleInvite = useCallback(() => {
    if (backend.connected) backend.generateInvite();
    setShowInvite(true);
    addToast('Invite code generated', 'info');
  }, [backend, addToast]);

  const currentMessages = selectedDM
    ? dmMessages[selectedDM] || []
    : localMessages.filter(m => m.channel === selectedChannel);

  const username = backend.settings?.username || backend.status?.nodeId?.slice(0, 8) || 'User';
  const avatarColor = backend.settings?.avatarColor || '#5865f2';

  return (
    <div className="h-screen flex overflow-hidden bg-[#313338] flex-col md:flex-row">
      {/* Server sidebar */}
      <div className="md:w-[72px] flex-shrink-0 border-r border-[#1f2023]">
        <ServerSidebar
          networks={networks}
          selected={selectedNetwork}
          onSelect={handleSelectNetwork}
          onCreate={() => setShowCreateModal(true)}
          onJoin={() => setShowJoinModal(true)}
        />
      </div>

      {/* Main content area */}
      <div className="flex-1 flex flex-col md:flex-row overflow-hidden">
        {/* Channel sidebar */}
        <div className="w-60 md:w-64 flex-shrink-0 border-r border-[#1f2023]">
          <ChannelSidebar
            networkName={currentNetwork}
            channels={localChannels}
            selectedChannel={selectedChannel}
            onSelectChannel={handleSelectChannel}
            onCreateChannel={handleCreateChannel}
            onDeleteChannel={handleDeleteChannel}
            dmConversations={backend.dmConversations}
            onSelectDM={handleSelectDM}
            selectedDM={selectedDM}
            onOpenSettings={() => setShowSettings(true)}
            username={username}
            avatarColor={avatarColor}
            unreadCounts={backend.unreadCounts}
            inviteCode={backend.inviteCode}
            onShowInvite={handleInvite}
          />
        </div>

        {/* Chat area */}
        <div className="flex-1 flex flex-col min-w-0 bg-[#313338]">
          <ChatArea
            channelName={selectedDM ? dmPartnerName : selectedChannel}
            memberCount={peers.length + 1}
            messages={currentMessages}
            onSendMessage={handleSendMessage}
            onFileShare={handleFileShare}
            onTyping={handleTyping}
            onInvite={!selectedDM ? handleInvite : undefined}
            isDM={!!selectedDM}
            dmPartner={dmPartnerName}
            typingUsers={backend.typingUsers.filter(u => u !== username)}
            username={username}
            scrollPositions={scrollPositions}
            scrollKey={selectedDM || selectedChannel}
          />
          <FileTransferBar transfers={backend.transfers} />
        </div>

        {/* Members panel */}
        <div className="w-60 md:w-64 flex-shrink-0 border-l border-[#1f2023]">
          <MembersPanel
            peers={peers}
            myName={username}
            myNodeId={backend.status?.nodeId || ''}
            myVirtualIp={backend.status?.virtualIp || ''}
            dhtDetail={backend.dhtDetail}
            friends={backend.friends}
            onPing={backend.pingPeer}
            onSendDm={(peerId) => {
              const peer = peers.find(p => p.id === peerId);
              if (peer) handleSelectDM(peer.virtualIp, peer.name);
            }}
            onSendFile={(peerId) => {
              if (backend.connected) {
                const peer = peers.find(p => p.id === peerId);
                if (peer) backend.sendFile(peer.virtualIp, '');
              }
            }}
            onAddFriend={backend.addFriend}
            onRemoveFriend={backend.removeFriend}
            onRefreshDHT={backend.getDHTDetail}
          />
        </div>
      </div>

      <div className="flex items-center gap-2 p-2 border-b border-white/5 bg-[#313338]">
        <button
          onClick={() => setShowVoiceChat(true)}
          className="p-2 rounded hover:bg-[#35373c] hover:text-gray-200 transition-colors"
          title="Голосовой чат"
        >
          <Mic size={18} />
        </button>
      </div>
      {/* Activity Feed */}
      <ActivityFeed entries={activityFeed} />

      {/* Settings Modal */}
      {showSettings && (
        <SettingsModal
          settings={backend.settings}
          networkInfo={backend.status ? {
            nodeId: backend.status.nodeId,
            virtualIp: backend.status.virtualIp,
            network: backend.status.network,
            peerCount: backend.status.peerCount,
            dhtCount: backend.status.dhtCount,
          } : null}
          onSave={(partial) => {
            if (backend.connected) {
              backend.updateSettings(partial);
            }
          }}
          onClose={() => setShowSettings(false)}
        />
      )}

      {/* Invite Modal */}
      {showInvite && (
        <InviteModal
          inviteCode={backend.inviteCode}
          onClose={() => setShowInvite(false)}
        />
      )}

      {/* Create Network Modal */}
      {showCreateModal && (
        <NetworkModal mode="create" onClose={() => setShowCreateModal(false)}
          onCreate={(name, _pw, _desc) => handleCreateNetwork(name)}
          onJoin={() => {}} />
      )}

      {/* Join Network Modal */}
      {showJoinModal && (
        <NetworkModal mode="join" onClose={() => setShowJoinModal(false)}
          onCreate={() => {}} onJoin={(code) => handleJoinNetwork(code)} />
      )}
      <VoiceChatOverlay 
        peers={peers} 
        onClose={() => setShowVoiceChat(false)} 
        isOpen={showVoiceChat} 
      />
      <ToastContainer toasts={toasts} />
    </div>
  );
}
