<<<<<<< Updated upstream
import { useState, memo, useCallback, useMemo } from 'react';
=======
import { useState } from 'react';
import { ANIMATION_DURATION } from '../design-system/tokens';
>>>>>>> Stashed changes

interface ServerSidebarProps {
  networks: string[];
  selected: string;
  onSelect: (name: string) => void;
  onCreate: () => void;
  onJoin: () => void;
}

function ServerSidebar({ networks, selected, onSelect, onCreate, onJoin }: ServerSidebarProps) {
  const [hovered, setHovered] = useState<string | null>(null);

  const handleSelect = useCallback((name: string) => {
    if (networks.length > 0) onSelect(name);
  }, [networks, onSelect]);

  const handleHover = useCallback((name: string | null) => {
    setHovered(name);
  }, []);

  const networkButtons = useMemo(() => {
    if (!networks) return [];
    return networks.map(name => {
      const initial = name.charAt(0).toUpperCase();
      const isSelected = selected === name;
      const isHovered = hovered === name;
      return (
        <div key={name} className="relative flex items-center">
          <div
            className={`absolute left-0 w-1 rounded-r-full bg-white transition-all duration-200 ${
              isSelected ? 'h-10' : isHovered ? 'h-5' : 'h-0'
            }`}
          />
          <button
            onClick={() => handleSelect(name)}
            onMouseEnter={() => handleHover(name)}
            onMouseLeave={() => handleHover(null)}
            className={`w-12 h-12 flex items-center justify-center text-sm font-bold transition-all duration-200 ${
              isSelected
                ? 'bg-[#5865f2] text-white rounded-[16px]'
                : 'bg-[#313338] text-gray-400 hover:bg-[#5865f2] hover:text-white hover:rounded-[16px] rounded-[24px]'
            }`}
            title={name}
          >
            {initial}
          </button>
        </div>
      );
    });
  }, [networks, selected, hovered, handleSelect, handleHover]);

  return (
    <div className="w-[72px] bg-[#1e2024] flex flex-col items-center py-3 gap-2 overflow-y-auto flex-shrink-0" role="navigation" aria-label="Server network navigation">
      {/* Home / default button */}
      <button
<<<<<<< Updated upstream
        onClick={() => networks.length > 0 && handleSelect(networks[0])}
        className={`w-12 h-12 rounded-[24px] flex items-center justify-center text-sm font-semibold transition-all duration-200 ${
=======
        onClick={() => networks.length > 0 && onSelect(networks[0])}
        className={`w-12 h-12 rounded-[24px] flex items-center justify-center text-sm font-semibold transition-all duration-[${ANIMATION_DURATION.fast}ms] ${
>>>>>>> Stashed changes
          selected === '' ? 'bg-[#5865f2] text-white rounded-[16px]' : 'bg-[#313338] text-gray-400 hover:bg-[#5865f2] hover:text-white hover:rounded-[16px]'
        }`}
        aria-label="Select default network"
      >
        P2P
      </button>

      <div className="w-8 h-[2px] bg-[#35363c] rounded-full my-1" />

<<<<<<< Updated upstream
      {networkButtons}
=======
      {networks.map(name => {
        const initial = name.charAt(0).toUpperCase();
        const isSelected = selected === name;
        const isHovered = hovered === name;
        return (
          <div key={name} className="relative flex items-center">
            {/* Left indicator bar */}
            <div
              className={`absolute left-0 w-1 rounded-r-full bg-white transition-all duration-[${ANIMATION_DURATION.fast}ms] ${
                isSelected ? 'h-10' : isHovered ? 'h-5' : 'h-0'
              }`}
            />
            <button
              onClick={() => onSelect(name)}
              onMouseEnter={() => setHovered(name)}
              onMouseLeave={() => setHovered(null)}
              className={`w-12 h-12 flex items-center justify-center text-sm font-bold transition-all duration-[${ANIMATION_DURATION.fast}ms] ${
                isSelected
                  ? 'bg-[#5865f2] text-white rounded-[16px]'
                  : 'bg-[#313338] text-gray-400 hover:bg-[#5865f2] hover:text-white hover:rounded-[16px] rounded-[24px]'
              }`}
              aria-label={`Select network ${name}`}
            >
              {initial}
            </button>
          </div>
        );
      })}
>>>>>>> Stashed changes

      <div className="w-8 h-[2px] bg-[#35363c] rounded-full my-1" />

      {/* Create button */}
      <button
        onClick={onCreate}
        className="w-12 h-12 rounded-[24px] bg-[#313338] text-green-500 hover:bg-[#23a55a] hover:text-white hover:rounded-[16px] flex items-center justify-center transition-all duration-[${ANIMATION_DURATION.fast}ms] text-xl font-light"
        aria-label="Create new network"
      >
        +
      </button>

      {/* Join button */}
      <button
        onClick={onJoin}
        className="w-12 h-12 rounded-[24px] bg-[#313338] text-green-500 hover:bg-[#23a55a] hover:text-white hover:rounded-[16px] flex items-center justify-center transition-all duration-[${ANIMATION_DURATION.fast}ms]"
        aria-label="Join network"
      >
        <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
          <path d="M15 3h4a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-4" />
          <polyline points="10 17 15 12 10 7" />
          <line x1="15" y1="12" x2="3" y2="12" />
        </svg>
      </button>
    </div>
  );
}

export default memo(ServerSidebar);
