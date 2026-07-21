import { useState, useRef, useEffect, useCallback, memo, useMemo } from 'react';
import { Hash, Users, Paperclip, Send, Edit2, Trash2, Link, X, AtSign, Smile, Pin, Copy, Reply } from 'lucide-react';
import type { ChannelMessage } from '../types';
import EmojiPicker from './EmojiPicker';

interface ChatAreaProps {
  channelName: string;
  memberCount: number;
  messages: ChannelMessage[];
  onSendMessage: (text: string) => void;
  onFileShare?: (file: File) => void;
  onTyping?: () => void;
  onInvite?: () => void;
  isDM?: boolean;
  dmPartner?: string;
  typingUsers?: string[];
  username?: string;
  scrollPositions?: React.MutableRefObject<Record<string, number>>;
  scrollKey?: string;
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

function renderTextWithLinks(text: string) {
  // Handle code blocks first
  const codeBlockRegex = /```([\s\S]*?)```/g;
  const parts = text.split(codeBlockRegex);

  return parts.map((part, i) => {
    if (i % 2 === 1) {
      // Code block
      return (
        <pre key={i} className="bg-[#1e1f22] border border-[#1f2023] rounded p-3 my-1 text-[13px] font-mono text-gray-300 overflow-x-auto">
          <code>{part.trim()}</code>
        </pre>
      );
    }
    return <span key={i}>{renderInlineFormatting(part)}</span>;
  });
}

function renderInlineFormatting(text: string) {
  const regex = /(\*\*(.+?)\*\*)|(`(.+?)`)|(\*(.+?)\*)|(__(.+?)__)|(https?:\/\/[^\s]+)/g;
  const parts = [];
  let lastIndex = 0;
  let match;

  while ((match = regex.exec(text)) !== null) {
    if (match.index > lastIndex) {
      parts.push(text.slice(lastIndex, match.index));
    }
    if (match[2]) {
      parts.push(<strong key={match.index} className="font-bold">{match[2]}</strong>);
    } else if (match[4]) {
      parts.push(<code key={match.index} className="bg-[#1e1f22] px-1 py-0.5 rounded text-[13px] font-mono text-[#e9a040]">{match[4]}</code>);
    } else if (match[6]) {
      parts.push(<em key={match.index} className="italic">{match[6]}</em>);
    } else if (match[8]) {
      parts.push(<strong key={match.index} className="font-bold">{match[8]}</strong>);
    } else if (match[9]) {
      parts.push(
        <a key={match.index} href={match[9]} target="_blank" rel="noopener noreferrer"
          className="text-[#00aff4] hover:underline break-all">{match[9]}</a>
      );
    }
    lastIndex = match.index + match[0].length;
  }

  if (lastIndex < text.length) {
    parts.push(text.slice(lastIndex));
  }

  return parts.length > 0 ? parts : text;
}

function ChatArea({ channelName, memberCount, messages, onSendMessage, onFileShare, onTyping, onInvite, isDM, dmPartner, typingUsers = [], username = '', scrollPositions, scrollKey }: ChatAreaProps) {
  const [input, setInput] = useState('');
  const [hoveredMsg, setHoveredMsg] = useState<string | null>(null);
  const [editingMsg, setEditingMsg] = useState<string | null>(null);
  const [editText, setEditText] = useState('');
  const [showEmojiPicker, setShowEmojiPicker] = useState(false);
  const [isDragging, setIsDragging] = useState(false);
  const bottomRef = useRef<HTMLDivElement>(null);
  const fileInputRef = useRef<HTMLInputElement>(null);
  const typingTimerRef = useRef<number | undefined>(undefined);

  const containerRef = useRef<HTMLDivElement>(null);

  const sortedMessages = useMemo(() => {
    if (!messages) return [];
    return [...messages].sort((a, b) => a.timestamp.getTime() - b.timestamp.getTime());
  }, [messages]);

  useEffect(() => {
    if (scrollPositions && scrollKey) {
      const saved = scrollPositions.current[scrollKey];
      if (saved && containerRef.current) {
        containerRef.current.scrollTop = saved;
      } else {
        bottomRef.current?.scrollIntoView({ behavior: 'smooth' });
      }
    }
  }, [scrollKey, messages.length]);

  const saveScrollPosition = useCallback(() => {
    if (scrollPositions && scrollKey && containerRef.current) {
      scrollPositions.current[scrollKey] = containerRef.current.scrollTop;
    }
  }, [scrollPositions, scrollKey]);

  useEffect(() => {
    const handler = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        if (editingMsg) { setEditingMsg(null); setEditText(''); }
      }
      if (e.ctrlKey && e.key === 'e' && !editingMsg && messages.length > 0) {
        const myLastMsg = [...messages].reverse().find(m => m.sender === 'You' || m.sender === username);
        if (myLastMsg) { setEditingMsg(myLastMsg.id); setEditText(myLastMsg.text); e.preventDefault(); }
      }
    };
    window.addEventListener('keydown', handler);
    return () => {
      window.removeEventListener('keydown', handler);
      if (typingTimerRef.current) clearTimeout(typingTimerRef.current);
    };
  }, [editingMsg, messages]);

  const handleDragOver = (e: React.DragEvent) => { e.preventDefault(); setIsDragging(true); };
  const handleDragLeave = () => setIsDragging(false);
  const handleDrop = (e: React.DragEvent) => {
    e.preventDefault();
    setIsDragging(false);
    if (e.dataTransfer.files.length > 0 && onFileShare) {
      onFileShare(e.dataTransfer.files[0]);
    }
  };

  const handleSend = useCallback(() => {
    const trimmed = input.trim();
    if (!trimmed) return;
    onSendMessage(trimmed);
    setInput('');
  }, [input, onSendMessage]);

  const handleFileSelect = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (file && onFileShare) {
      onFileShare(file);
    }
    e.target.value = '';
  };

  const handleInput = (value: string) => {
    setInput(value);
    if (onTyping) {
      if (typingTimerRef.current) clearTimeout(typingTimerRef.current);
      typingTimerRef.current = window.setTimeout(() => {
        onTyping();
      }, 500);
    }
  };

  const handleEditSave = useCallback((msgId: string) => {
    setEditingMsg(null);
    setEditText('');
  }, []);

  return (
    <div className="flex-1 flex flex-col min-w-0 bg-[#313338]">
      {/* Channel header */}
      <div className="h-12 px-4 flex items-center border-b border-[#1f2023] shadow-sm flex-shrink-0">
        {isDM ? (
          <>
            <AtSign size={20} className="text-gray-500 mr-1.5" />
            <span className="text-white font-semibold text-[15px]">{dmPartner}</span>
          </>
        ) : (
          <>
            <Hash size={20} className="text-gray-500 mr-1.5" />
            <span className="text-white font-semibold text-[15px]">{channelName}</span>
            <div className="w-px h-6 bg-gray-600 mx-3" />
            <span className="text-gray-400 text-sm truncate">
              {channelName} — P2P chat channel
            </span>
          </>
        )}
        <div className="ml-auto flex items-center gap-2 text-gray-400">
          {!isDM && onInvite && (
            <button
              onClick={onInvite}
              className="p-1.5 rounded hover:bg-[#35373c] hover:text-gray-200 transition-colors"
              title="Invite"
            >
              <Link size={16} />
            </button>
          )}
          <Users size={16} />
          <span className="text-sm">{memberCount}</span>
        </div>
      </div>

      {/* Messages area */}
      <div ref={containerRef} onScroll={saveScrollPosition} onDragOver={handleDragOver} onDragLeave={handleDragLeave} onDrop={handleDrop}
        className="flex-1 overflow-y-auto px-4 py-2 relative">
        {isDragging && (
          <div className="absolute inset-0 bg-[#5865f2]/10 border-2 border-dashed border-[#5865f2] rounded-lg z-10 flex items-center justify-center pointer-events-none">
            <div className="text-[#5865f2] text-sm font-medium">Drop file here to upload</div>
          </div>
        )}
        {messages.length === 0 && (
          <div className="flex flex-col items-center justify-center h-full text-gray-500">
            {isDM ? (
              <>
                <AtSign size={48} className="mb-2 opacity-30" />
                <p className="text-lg font-medium text-gray-400">Direct Message with {dmPartner}</p>
                <p className="text-sm mt-1">This is the beginning of your conversation.</p>
              </>
            ) : (
              <>
                <Hash size={48} className="mb-2 opacity-30" />
                <p className="text-lg font-medium text-gray-400">Welcome to #{channelName}</p>
                <p className="text-sm mt-1">This is the start of the channel.</p>
              </>
            )}
          </div>
        )}

        {sortedMessages.map(msg => {
          const color = getAvatarColor(msg.senderName || '');
          const isOwn = msg.senderName === 'User' || msg.sender === 'local';
          const isEditing = editingMsg === msg.id;

          return (
            <div
              key={msg.id}
              className="flex gap-3 py-1.5 px-2 -mx-2 rounded hover:bg-[#2e3035] group relative"
              onMouseEnter={() => setHoveredMsg(msg.id)}
              onMouseLeave={() => setHoveredMsg(null)}
            >
              <div
                className="w-10 h-10 rounded-full flex items-center justify-center text-white text-sm font-bold flex-shrink-0 mt-0.5"
                style={{ backgroundColor: color }}
              >
                {getInitial(msg.senderName ?? msg.sender ?? 'Unknown')}
              </div>
              <div className="min-w-0 flex-1">
                <div className="flex items-baseline gap-2">
                  <span className="font-medium text-white text-[15px]">{msg.senderName}</span>
                  <span className="text-[11px] text-gray-500">{formatTime(msg.timestamp)}</span>
                </div>
                {isEditing ? (
                  <div className="flex items-center gap-2 mt-1">
                    <input
                      autoFocus
                      value={editText}
                      onChange={e => setEditText(e.target.value)}
                      onKeyDown={e => {
                        if (e.key === 'Enter') handleEditSave(msg.id);
                        if (e.key === 'Escape') { setEditingMsg(null); setEditText(''); }
                      }}
                      className="flex-1 px-2 py-1 rounded bg-[#1e1f22] border border-[#5865f2] text-sm text-white outline-none"
                    />
                  </div>
                ) : (
                  <p className="text-gray-200 text-[15px] break-words">{renderTextWithLinks(msg.text)}</p>
                )}
              </div>

              {/* Hover actions */}
              {hoveredMsg === msg.id && !isEditing && (
                <div className="absolute right-2 -top-3 flex items-center gap-0.5 bg-[#2b2d31] border border-[#1f2023] rounded-lg shadow-lg px-1 py-0.5">
                  <button onClick={() => navigator.clipboard.writeText(msg.text)}
                    className="p-1 rounded hover:bg-[#35373c] text-gray-400 hover:text-gray-200 transition-colors"
                    title="Copy text">
                    <Copy size={14} />
                  </button>
                  {isOwn && (
                    <button onClick={() => { setEditingMsg(msg.id); setEditText(msg.text); }}
                      className="p-1 rounded hover:bg-[#35373c] text-gray-400 hover:text-gray-200 transition-colors"
                      title="Edit">
                      <Edit2 size={14} />
                    </button>
                  )}
                  {isOwn && (
                    <button className="p-1 rounded hover:bg-red-500/10 text-gray-400 hover:text-red-400 transition-colors"
                      title="Delete">
                      <Trash2 size={14} />
                    </button>
                  )}
                  <button className="p-1 rounded hover:bg-[#35373c] text-gray-400 hover:text-gray-200 transition-colors"
                    title="Pin">
                    <Pin size={14} />
                  </button>
                </div>
              )}
            </div>
          );
        })}
        <div ref={bottomRef} />
      </div>

      {/* Typing indicator */}
      <div className="px-4 h-5 flex-shrink-0">
        {typingUsers.length > 0 && (
          <span className="text-[11px] text-gray-400 italic">
            {typingUsers.length === 1 ? `${typingUsers[0]} is typing` : `${typingUsers.length} people are typing`}
            <span className="inline-flex w-4 ml-1">
              <span className="animate-[typing_1.4s_infinite] [animation-delay:0s]">.</span>
              <span className="animate-[typing_1.4s_infinite] [animation-delay:0.2s]">.</span>
              <span className="animate-[typing_1.4s_infinite] [animation-delay:0.4s]">.</span>
            </span>
          </span>
        )}
      </div>

      {/* Message input */}
      <div className="px-4 pb-4 pt-1 flex-shrink-0">
        <div className="flex items-center bg-[#383a40] rounded-lg px-4">
          {onFileShare && (
            <>
              <input
                ref={fileInputRef}
                type="file"
                className="hidden"
                onChange={handleFileSelect}
              />
              <button
                onClick={() => fileInputRef.current?.click()}
                className="text-gray-400 hover:text-gray-200 mr-3 flex-shrink-0 transition-colors"
                title="Attach file"
              >
                <Paperclip size={20} />
              </button>
            </>
          )}
          <input
            value={input}
            onChange={e => handleInput(e.target.value)}
            onKeyDown={e => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); handleSend(); } }}
            placeholder={isDM ? `Message @${dmPartner}` : `Message #${channelName}`}
            className="flex-1 bg-transparent text-[15px] text-gray-100 placeholder-gray-500 outline-none py-2.5"
          />
          <div className="relative">
            <button
              onClick={() => setShowEmojiPicker(!showEmojiPicker)}
              className="text-gray-400 hover:text-gray-200 mr-2 flex-shrink-0 transition-colors"
              title="Emoji"
            >
              <Smile size={20} />
            </button>
            {showEmojiPicker && (
              <EmojiPicker
                onSelect={(emoji) => setInput(prev => prev + emoji)}
                onClose={() => setShowEmojiPicker(false)}
              />
            )}
          </div>
          <button
            onClick={handleSend}
            disabled={!input.trim()}
            className="text-gray-400 hover:text-white disabled:opacity-30 disabled:hover:text-gray-400 transition-colors ml-2 flex-shrink-0"
          >
            <Send size={20} />
          </button>
        </div>
      </div>
    </div>
  );
}

export default memo(ChatArea);
