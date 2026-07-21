import { useState, useEffect, useCallback, useRef } from 'react';
import { useBackend, backendPeersToFrontend } from './hooks/useBackend';
import ServerSidebar from './components/ServerSidebar';
import ChannelSidebar from './components/ChannelSidebar';
import ChatArea from './components/ChatArea';
import MembersPanel from './components/MembersPanel';
import SettingsModal from './components/SettingsModal';
import InviteModal from './components/InviteModal';
import NetworkModal from './components/NetworkModal';
import ActivityFeed, { type ActivityEntry } from './components/ActivityFeed';
import FileTransferBar, { type TransferInfo } from './components/FileTransferBar';
import type { Channel, ChannelMessage, DMConversation } from './types';

const DEFAULT_CHANNEL = 'general';

export default function App() {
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
  }, [backend, addActivity]);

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
  }, [backend]);

  const currentMessages = selectedDM
    ? dmMessages[selectedDM] || []
    : localMessages.filter(m => m.channel === selectedChannel);

  const username = backend.settings?.username || backend.status?.nodeId?.slice(0, 8) || 'User';
  const avatarColor = backend.settings?.avatarColor || '#5865f2';

  return (
<<<<<<< HEAD
    <div className="h-screen flex overflow-hidden bg-[#313338]">
      {/* Server sidebar */}
      <ServerSidebar
        networks={networks}
        selected={selectedNetwork}
        onSelect={handleSelectNetwork}
        onCreate={() => setShowCreateModal(true)}
        onJoin={() => setShowJoinModal(true)}
      />

      {/* Channel sidebar */}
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

      {/* Chat area */}
      <div className="flex-1 flex flex-col min-w-0">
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
=======
    <div className="h-screen flex flex-col bg-[#131826] overflow-hidden">
      <Titlebar settings={settings} onOpenSettings={() => setSettingsOpen(true)} connectionCount={totalConnected} />
      <div className="flex flex-1 min-h-0">
        <Sidebar networks={networks} selectedId={selectedNetworkId} onSelect={setSelectedNetworkId} onCreateNetwork={() => setIsCreatingNetwork(true)} onJoinNetwork={() => setIsJoiningNetwork(true)} />
        <main className="flex-1 flex flex-col min-w-0">
          {selectedNetwork ? (
            <>
              <NetworkHeader network={selectedNetwork} stats={stats} onLeave={() => leaveNetwork(selectedNetworkId)} />
              <div className="flex items-center gap-1 px-6 pt-3 border-b border-white/5 bg-[#161b28] flex-shrink-0">
                <TabButton icon={<LayoutGrid size={12} />} label="Members" count={selectedNetwork.peers.length + 1} active={tab === 'peers'} onClick={() => setTab('peers')} />
                <TabButton icon={<Activity size={12} />} label="DHT Nodes" count={MOCK_DHT_NODES.length} active={tab === 'dht'} onClick={() => setTab('dht')} />
              </div>
              <div className="flex-1 overflow-auto bg-[#161b28]">
                {tab === 'peers' && <PeerTable peers={selectedNetwork.peers} myVirtualIp={selectedNetwork.myVirtualIp} onToggle={p => togglePeerConnection(selectedNetworkId, p)} onDelete={p => deletePeer(selectedNetworkId, p)} />}
                {tab === 'dht' && <div className="p-4"><DHTPanel nodes={MOCK_DHT_NODES} /></div>}
              </div>
              <div className="flex-shrink-0 border-t border-white/5">
                <button onClick={() => setLogExpanded(v => !v)} className="w-full flex items-center gap-2 px-4 py-2 bg-[#111520] hover:bg-[#13182a] transition-colors text-left">
                  {logExpanded ? <ChevronDown size={11} className="text-gray-500" /> : <ChevronRight size={11} className="text-gray-500" />}
                  <span className="text-[10px] uppercase tracking-widest text-gray-500 font-semibold">System Log</span>
                  <span className="text-[10px] bg-white/5 text-gray-500 px-1.5 py-0.5 rounded">{logs.length}</span>
                </button>
                {logExpanded && <LogPanel logs={[...logs].reverse()} onClear={() => addLog('info', 'Log cleared', 'UI')} />}
              </div>
              <StatsBar stats={stats} />
            </>
          ) : (
            <div className="flex-1 flex flex-col items-center justify-center gap-6 text-center px-8">
              <div className="w-16 h-16 rounded-2xl bg-blue-500/10 flex items-center justify-center"><LayoutGrid size={28} className="text-blue-400" /></div>
              <div><h3 className="text-xl font-semibold text-white mb-2">No network selected</h3><p className="text-gray-500 text-sm max-w-sm">Create or join a network via DHT peer discovery.</p></div>
              <div className="flex gap-3">
                <button onClick={() => setIsCreatingNetwork(true)} className="px-5 py-2.5 rounded-xl bg-blue-600 hover:bg-blue-500 text-white text-sm font-medium transition-colors">Create Network</button>
                <button onClick={() => setIsJoiningNetwork(true)} className="px-5 py-2.5 rounded-xl bg-white/5 hover:bg-white/10 text-gray-300 text-sm font-medium transition-colors border border-white/10">Join Network</button>
              </div>
            </div>
          )}
        </main>
>>>>>>> ddedbf7c35d313d55f73d591a0c40fcb77a8f4a2
      </div>

      {/* Members panel */}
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
    </div>
  );
}
<<<<<<< HEAD
=======

function TabButton({ icon, label, count, active, onClick }: { icon: React.ReactNode; label: string; count: number; active: boolean; onClick: () => void }) {
  return (
    <button onClick={onClick} className={`flex items-center gap-1.5 px-3 py-2 text-xs font-medium border-b-2 transition-colors ${active ? 'border-blue-500 text-white' : 'border-transparent text-gray-500 hover:text-gray-300'}`}>
      {icon}{label}
      <span className={`px-1.5 py-0.5 rounded-full text-[10px] ${active ? 'bg-blue-500/20 text-blue-300' : 'bg-white/5 text-gray-500'}`}>{count}</span>
    </button>
  );
}
>>>>>>> ddedbf7c35d313d55f73d591a0c40fcb77a8f4a2
