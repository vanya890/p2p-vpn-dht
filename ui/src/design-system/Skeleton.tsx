import { cn } from './cn';
import { memo } from 'react';
import { Spinner } from './Spinner';

const Skeleton = memo(function Skeleton({ className, animation = 'pulse' }: { className?: string; animation?: 'pulse' | 'wave' }) {
  return (
    <div
      className={cn(
        'bg-white/10 animate-pulse rounded',
        animation === 'wave' && 'animate-[wave_2s_infinite]',
        className
      )}
    />
  );
});

const CardSkeleton = memo(function CardSkeleton({ className }: { className?: string }) {
  return (
    <div className={cn('bg-[#1e1f22] rounded-xl p-4 space-y-3', className)}>
      <Skeleton className="h-4 w-1/2" />
      <Skeleton className="h-4 w-3/4" />
      <Skeleton className="h-4 w-2/3" />
    </div>
  );
});

const ListSkeleton = memo(function ListSkeleton({ count = 3, className }: { count?: number; className?: string }) {
  return (
    <div className={cn('space-y-2', className)}>
      {Array.from({ length: count }).map((_, i) => (
        <div key={i} className="flex items-center gap-3">
          <div className="w-8 h-8 rounded-full bg-white/10 animate-pulse" />
          <div className="flex-1 space-y-2">
            <Skeleton className="h-3 w-1/2" />
            <Skeleton className="h-3 w-1/3" />
          </div>
        </div>
      ))}
    </div>
  );
});

export { Skeleton, CardSkeleton, ListSkeleton };
