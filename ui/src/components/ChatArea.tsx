import { useState, useRef, useEffect } from 'react';
import { Hash, Users } from 'lucide-react';
import type { ChannelMessage } from '../types';

interface ChatAreaProps {
  channelName: string;
  memberCount: number;
  messages: ChannelMessage[];
  onSendMessage: (text: string) => void;
}

function formatTime(date: Date) {
  const now = new Date();
  const d = new Date(date);
  const isToday = d.toDateString() === now.toDateString();
  const time = d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
  if (isToday) return `Today at ${time}`;
  return `${d.toLocaleDateString()} ${time}`;
}

function getAvatarColor(name: string) {
  const colors = ['#5865f2', '#eb459e', '#fee75c', '#57f287', '#ed4245', '#f47b67', '#e9a040'];
  let hash = 0;
  for (let i = 0; i < name.length; i++) hash = name.charCodeAt(i) + ((hash << 5) - hash);
  return colors[Math.abs(hash) % colors.length];
}

function getInitial(name: string) {
  return name.charAt(0).toUpperCase();
}

export default function ChatArea({ channelName, memberCount, messages, onSendMessage }: ChatAreaProps) {
  const [input, setInput] = useState('');
  const bottomRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: 'smooth' });
  }, [messages.length]);

  const handleSend = () => {
    const trimmed = input.trim();
    if (!trimmed) return;
    onSendMessage(trimmed);
    setInput('');
  };

  return (
    <div className="flex-1 flex flex-col min-w-0 bg-[#313338]">
      {/* Channel header */}
      <div className="h-12 px-4 flex items-center border-b border-[#1f2023] shadow-sm flex-shrink-0">
        <Hash size={20} className="text-gray-500 mr-1.5" />
        <span className="text-white font-semibold text-[15px]">{channelName}</span>
        <div className="w-px h-6 bg-gray-600 mx-3" />
        <span className="text-gray-400 text-sm truncate">
          {channelName} — P2P chat channel
        </span>
        <div className="ml-auto flex items-center gap-1 text-gray-400">
          <Users size={16} />
          <span className="text-sm">{memberCount}</span>
        </div>
      </div>

      {/* Messages area */}
      <div className="flex-1 overflow-y-auto px-4 py-2">
        {messages.length === 0 && (
          <div className="flex flex-col items-center justify-center h-full text-gray-500">
            <Hash size={48} className="mb-2 opacity-30" />
            <p className="text-lg font-medium text-gray-400">Welcome to #{channelName}</p>
            <p className="text-sm mt-1">This is the start of the channel.</p>
          </div>
        )}

        {messages.map(msg => {
          const color = getAvatarColor(msg.senderName);
          return (
            <div key={msg.id} className="flex gap-3 py-1.5 px-2 -mx-2 rounded hover:bg-[#2e3035] group">
              <div
                className="w-10 h-10 rounded-full flex items-center justify-center text-white text-sm font-bold flex-shrink-0 mt-0.5"
                style={{ backgroundColor: color }}
              >
                {getInitial(msg.senderName)}
              </div>
              <div className="min-w-0 flex-1">
                <div className="flex items-baseline gap-2">
                  <span className="font-medium text-white text-[15px]">{msg.senderName}</span>
                  <span className="text-[11px] text-gray-500">{formatTime(msg.timestamp)}</span>
                </div>
                <p className="text-gray-200 text-[15px] break-words">{msg.text}</p>
              </div>
            </div>
          );
        })}
        <div ref={bottomRef} />
      </div>

      {/* Message input */}
      <div className="px-4 pb-4 pt-1 flex-shrink-0">
        <div className="flex items-center bg-[#383a40] rounded-lg px-4">
          <button className="text-gray-400 hover:text-gray-200 mr-3 flex-shrink-0">
            <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
              <circle cx="12" cy="12" r="10" />
              <line x1="12" y1="8" x2="12" y2="16" />
              <line x1="8" y1="12" x2="16" y2="12" />
            </svg>
          </button>
          <input
            value={input}
            onChange={e => setInput(e.target.value)}
            onKeyDown={e => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); handleSend(); } }}
            placeholder={`Message #${channelName}`}
            className="flex-1 bg-transparent text-[15px] text-gray-100 placeholder-gray-500 outline-none py-2.5"
          />
          <button
            onClick={handleSend}
            disabled={!input.trim()}
            className="text-gray-400 hover:text-white disabled:opacity-30 disabled:hover:text-gray-400 transition-colors ml-2 flex-shrink-0"
          >
            <svg width="20" height="20" viewBox="0 0 24 24" fill="currentColor">
              <path d="M2.01 21L23 12 2.01 3 2 10l15 2-15 2z" />
            </svg>
          </button>
        </div>
      </div>
    </div>
  );
}
