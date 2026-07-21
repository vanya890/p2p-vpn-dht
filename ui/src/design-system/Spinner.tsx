import { memo } from 'react';

export const Spinner = memo(function Spinner({ size = 'md', className }: { size?: 'sm' | 'md' | 'lg'; className?: string }) {
  const sizes = {
    sm: 'w-4 h-4 border-2',
    md: 'w-8 h-8 border-3',
    lg: 'w-12 h-12 border-4',
  };

  return (
    <div
      className={`animate-spin rounded-full border-t-[#5865f2] border-r-[#5865f2] border-b-transparent border-l-transparent ${sizes[size]} ${className}`}
      role="status"
      aria-label="Loading"
    >
        <span className="sr-only">Loading...</span>
      </div>
    );
});
