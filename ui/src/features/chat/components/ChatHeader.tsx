import { memo } from 'react';
import { Hash, Users, Link, AtSign } from 'lucide-react';
import type { ChannelMessage } from '../../../types';

interface ChatHeaderProps {
  channelName: string;
  memberCount: number;
  isDM?: boolean;
  dmPartner?: string;
  onInvite?: () => void;
}

const ChatHeader = memo<ChatHeaderProps>(({ channelName, memberCount, isDM = false, dmPartner, onInvite }) => {
  return (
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
  );
});

ChatHeader.displayName = 'ChatHeader';

export default ChatHeader;
