import { useState, useRef, useEffect, memo, useMemo, useCallback } from 'react';

const EMOJI_CATEGORIES = [
  {
    name: 'Smileys',
    emojis: ['😀', '😃', '😄', '😁', '😆', '😅', '🤣', '😂', '🙂', '🙃', '😉', '😊', '😇', '🥰', '😍', '🤩', '😘', '😗', '😚', '😙', '🥲', '😋', '😛', '😜', '🤪', '😝', '🤑', '🤗', '🤭', '🫢', '🤫', '🤔', '🫡', '🤐', '🤨', '😐', '😑', '😶', '😏', '😒', '🙄', '😬', '😮‍💨', '🤥']
  },
  {
    name: 'Gestures',
    emojis: ['👍', '👎', '👊', '✊', '🤛', '🤜', '👏', '🙌', '🫶', '👐', '🤲', '🤝', '🙏', '✌️', '🤞', '🫰', '🤟', '🤘', '👌', '🤌', '🤏', '👈', '👉', '👆', '👇', '☝️', '✋', '🤚', '🖐️', '🖖', '👋', '🤙', '💪']
  },
  {
    name: 'Hearts',
    emojis: ['❤️', '🧡', '💛', '💚', '💙', '💜', '🖤', '🤍', '🤎', '💔', '❤️‍🔥', '❤️‍🩹', '❣️', '💕', '💞', '💓', '💗', '💖', '💘', '💝', '💟']
  },
  {
    name: 'Objects',
    emojis: ['🔥', '✨', '🌟', '💫', '⚡', '💥', '🎉', '🎊', '🎈', '🎁', '🏆', '🥇', '🥈', '🥉', '🏅', '⚽', '🏀', '🎯', '🎮', '🎲', '🧩', '🎭', '🎨', '🎵', '🎶', '🔔', '📱', '💻', '🖥️', '⌨️', '🖱️', '💾', '💿']
  },
  {
    name: 'Symbols',
    emojis: ['✅', '❌', '⭕', '❗', '❓', '‼️', '⁉️', '🚫', '⛔', '📛', '🔴', '🟠', '🟡', '🟢', '🔵', '🟣', '⚫', '⚪', '💯', '🆗', '🆕', '🆙', '🔝', '🔜', '🔄', '🔃', '🔄', '♈', '♉', '♊', '♋', '♌']
  },
  {
    name: 'Flags',
    emojis: ['🏁', '🚩', '🎌', '🏴', '🏳️', '🏳️‍🌈', '🏳️‍⚧️', '🇺🇸', '🇬🇧', '🇩🇪', '🇫🇷', '🇯🇵', '🇰🇷', '🇨🇳', '🇷🇺', '🇧🇷', '🇮🇳', '🇦🇺', '🇨🇦', '🇮🇹']
  },
  {
    name: 'Food',
    emojis: ['🍎', '🍊', '🍋', '🍌', '🍉', '🍇', '🍓', '🫐', '🍈', '🍒', '🍑', '🥭', '🍍', '🥝', '🍔', '🍟', '🍕', '🌭', '🌮', '🌯', '🍿', '🧁', '🍰', '🎂', '☕', '🍺', '🍷', '🥤', '🧃', '🍵']
  },
];

const RECENT_KEY = 'p2p-vpn-recent-emojis';

interface EmojiPickerProps {
  onSelect: (emoji: string) => void;
  onClose: () => void;
}

function EmojiPicker({ onSelect, onClose }: EmojiPickerProps) {
  const [selectedCategory, setSelectedCategory] = useState(0);
  const [search, setSearch] = useState('');
  const [recent, setRecent] = useState<string[]>([]);
  const ref = useRef<HTMLDivElement>(null);

  const handleSelect = useCallback((emoji: string) => {
    onSelect(emoji);
    const updated = [emoji, ...recent.filter(e => e !== emoji)].slice(0, 20);
    setRecent(updated);
    localStorage.setItem(RECENT_KEY, JSON.stringify(updated));
    onClose();
  }, [onSelect, recent, onClose]);

  useEffect(() => {
    try {
      const stored = localStorage.getItem(RECENT_KEY);
      if (stored) setRecent(JSON.parse(stored));
    } catch {}
  }, []);

  useEffect(() => {
    const handler = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) onClose();
    };
    document.addEventListener('mousedown', handler);
    return () => document.removeEventListener('mousedown', handler);
  }, [onClose]);

  const filteredEmojis = useMemo(() => search
    ? EMOJI_CATEGORIES.flatMap(c => c.emojis).filter(e => e.includes(search))
    : EMOJI_CATEGORIES[selectedCategory].emojis, [search, selectedCategory]);

  return (
    <div ref={ref} className="absolute bottom-full left-0 mb-2 w-[352px] bg-[#2b2d31] border border-[#1f2023] rounded-lg shadow-xl z-50 overflow-hidden">
      {/* Search */}
      <div className="p-2 border-b border-[#1f2023]">
        <input
          type="text"
          placeholder="Search emoji..."
          value={search}
          onChange={e => setSearch(e.target.value)}
          autoFocus
          className="w-full px-3 py-1.5 rounded-md bg-[#1e1f22] border border-[#1f2023] text-white text-sm placeholder-gray-500 outline-none focus:border-[#5865f2]"
        />
      </div>

      {/* Category tabs */}
      {!search && (
        <div className="flex border-b border-[#1f2023] px-1 py-1 gap-0.5">
          {EMOJI_CATEGORIES.map((cat, i) => (
            <button
              key={cat.name}
              onClick={() => setSelectedCategory(i)}
              className={`px-2 py-1 rounded text-[11px] font-medium transition-colors ${
                selectedCategory === i ? 'bg-[#5865f2]/20 text-[#5865f2]' : 'text-gray-500 hover:text-gray-300 hover:bg-white/5'
              }`}
            >
              {cat.name}
            </button>
          ))}
        </div>
      )}

      {/* Recent emojis */}
      {!search && recent.length > 0 && (
        <div className="px-2 pt-2">
          <div className="text-[10px] font-bold uppercase tracking-wide text-gray-500 mb-1">Recently Used</div>
          <div className="flex flex-wrap gap-0.5 mb-2">
            {recent.map((emoji, i) => (
              <button key={i} onClick={() => handleSelect(emoji)}
                className="w-8 h-8 flex items-center justify-center text-xl hover:bg-[#5865f2]/20 rounded transition-colors">
                {emoji}
              </button>
            ))}
          </div>
        </div>
      )}

      {/* Emoji grid */}
      <div className="p-2 max-h-[200px] overflow-y-auto">
        <div className="flex flex-wrap gap-0.5">
          {filteredEmojis.map((emoji, i) => (
            <button key={i} onClick={() => handleSelect(emoji)}
              className="w-8 h-8 flex items-center justify-center text-xl hover:bg-[#5865f2]/20 rounded transition-colors"
              title={emoji}>
              {emoji}
            </button>
          ))}
        </div>
        {filteredEmojis.length === 0 && (
          <div className="text-center text-gray-500 text-xs py-4">No emojis found</div>
        )}
      </div>
    </div>
  );
}

export default memo(EmojiPicker);
