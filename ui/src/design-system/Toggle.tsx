import { useEffect, useRef, useState, memo } from 'react';
import { cn } from './cn';
import { ANIMATION_DURATION } from './tokens';

interface ToggleProps {
  children?: React.ReactNode;
  variant?: 'default' | 'inline';
  label?: string;
  onChange?: (value: boolean) => void;
}

const Toggle = memo(function Toggle({ children, variant = 'default', label, onChange }: ToggleProps) {
  const [enabled, setEnabled] = useState(false);
  const buttonRef = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if (document.activeElement === buttonRef.current) {
        if (e.key === ' ' || e.key === 'Enter') {
          e.preventDefault();
          setEnabled((prev) => !prev);
          onChange?.(!enabled);
        }
      }
    };
    document.addEventListener('keydown', handleKeyDown);
    return () => document.removeEventListener('keydown', handleKeyDown);
  }, [onChange, enabled]);

  const baseClasses = 'relative inline-flex items-center transition-colors duration-[${ANIMATION_DURATION.normal}] focus:outline-none focus:ring-2 focus:ring-offset-2 focus:ring-offset-[#313338] focus:ring-[#5865f2]';
  
  const variants = {
    default: 'w-10 h-5 rounded-full',
    inline: 'w-9 h-5 rounded-full',
  };

  const knobVariants = {
    default: 'w-4 h-4 rounded-full shadow transform transition-transform duration-[${ANIMATION_DURATION.normal}]',
    inline: 'w-4 h-4 rounded-full shadow transform transition-transform duration-[${ANIMATION_DURATION.normal}]',
  };

  return (
    <button
      ref={buttonRef}
      role="switch"
      aria-checked={enabled}
      aria-label={label || 'Toggle switch'}
      aria-describedby={label ? `${label}-description` : undefined}
      onClick={() => {
        setEnabled((prev) => !prev);
        onChange?.(!enabled);
      }}
      className={cn(baseClasses, variants[variant])}
      type="button"
    >
      <span
        className={cn(
          knobVariants[variant],
          enabled ? 'translate-x-5 bg-[#23a55a]' : 'translate-x-0.5 bg-[#80848e]'
        )}
      />
      {children && (
        <span className="ml-2 text-sm text-gray-300 select-none">{children}</span>
      )}
      </button>
      {children && (
        <span className="ml-2 text-sm text-gray-300 select-none">{children}</span>
      )}
    </button>
  );
});

export { Toggle };
export type { ToggleProps };
export default Toggle;
