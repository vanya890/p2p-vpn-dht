import { useState, useEffect, useCallback } from 'react';
import { useBackend, backendPeersToFrontend } from './hooks/useBackend';
import ServerSidebar from './components/ServerSidebar';
import ChannelSidebar from './components/ChannelSidebar';
import ChatArea from './components/ChatArea';
import MembersPanel from './components/MembersPanel';
import type { Channel, ChannelMessage } from './types';

const DEFAULT_CHANNEL = 'general';

export default function App() {
  const backend = useBackend();
  const [selectedNetwork, setSelectedNetwork] = useState('');
  const [selectedChannel, setSelectedChannel] = useState(DEFAULT_CHANNEL);
  const [localChannels, setLocalChannels] = useState<Channel[]>([
    { id: 'general', name: 'general', network: '', createdAt: new Date() },
  ]);
  const [localMessages, setLocalMessages] = useState<ChannelMessage[]>([]);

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
      setLocalMessages(backend.messages);
    }
  }, [backend.messages]);

  // Ensure general channel exists
  useEffect(() => {
    if (!localChannels.find(c => c.name === DEFAULT_CHANNEL)) {
      setLocalChannels(prev => [
        { id: DEFAULT_CHANNEL, name: DEFAULT_CHANNEL, network: currentNetwork, createdAt: new Date() },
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
    }
  }, [backend.connected, currentNetwork]);

  const handleSelectNetwork = useCallback((name: string) => {
    setSelectedNetwork(name);
    setSelectedChannel(DEFAULT_CHANNEL);
    if (backend.connected) {
      backend.getChannels();
    }
  }, [backend]);

  const handleSelectChannel = useCallback((name: string) => {
    setSelectedChannel(name);
    if (backend.connected) {
      backend.getMessages(name);
    }
  }, [backend]);

  const handleCreateChannel = useCallback((name: string) => {
    if (backend.connected) {
      backend.createChannel(name);
    }
    // Optimistically add locally
    const newCh: Channel = { id: name, name, network: currentNetwork, createdAt: new Date() };
    setLocalChannels(prev => {
      if (prev.find(c => c.name === name)) return prev;
      return [...prev, newCh];
    });
    setSelectedChannel(name);
  }, [backend, currentNetwork]);

  const handleSendMessage = useCallback((text: string) => {
    const msg: ChannelMessage = {
      id: String(Date.now()),
      channel: selectedChannel,
      sender: backend.status?.nodeId || 'local',
      senderName: backend.status?.nodeId?.slice(0, 8) || 'User',
      text,
      timestamp: new Date(),
    };
    setLocalMessages(prev => [...prev, msg]);
    if (backend.connected) {
      backend.sendMessage(selectedChannel, text);
    }
  }, [backend, selectedChannel]);

  const currentMessages = localMessages.filter(m => m.channel === selectedChannel);

  return (
    <div className="h-screen flex overflow-hidden bg-[#313338]">
      {/* Server sidebar */}
      <ServerSidebar
        networks={networks}
        selected={selectedNetwork}
        onSelect={handleSelectNetwork}
        onCreate={() => backend.createNetworkBackend('new-network')}
        onJoin={() => {}}
      />

      {/* Channel sidebar */}
      <ChannelSidebar
        networkName={currentNetwork}
        channels={localChannels}
        selectedChannel={selectedChannel}
        onSelectChannel={handleSelectChannel}
        onCreateChannel={handleCreateChannel}
      />

      {/* Chat area */}
      <ChatArea
        channelName={selectedChannel}
        memberCount={peers.length + 1}
        messages={currentMessages}
        onSendMessage={handleSendMessage}
      />

      {/* Members panel */}
      <MembersPanel
        peers={peers}
        myName={backend.status?.nodeId?.slice(0, 8) || 'User'}
      />
    </div>
  );
}
