import { cn } from './cn';
import { memo } from 'react';

interface InputProps extends React.InputHTMLAttributes<HTMLInputElement> {
  label?: string;
  error?: string;
}

const Input = memo(function Input({ label, error, className, ...props }: InputProps) {
  return (
    <div className="space-y-1">
      {label && (
        <label className="block text-xs font-medium text-gray-400">
          {label}
        </label>
      )}
      <input
        className={cn(
          'w-full px-3 py-2 bg-[#1e1f22] border rounded-lg text-sm text-white placeholder-gray-600 focus:outline-none focus:ring-2 focus:ring-offset-2 focus:ring-offset-[#313338] transition-colors',
          error
            ? 'border-[#ed4245] focus:border-[#ed4245] focus:ring-[#ed4245]/20'
            : 'border-[#1f2023] focus:border-[#5865f2] focus:ring-[#5865f2]/20',
          className
        )}
        aria-invalid={!!error}
        aria-describedby={error ? `${label}-error` : undefined}
        {...props}
      />
      {error && (
        <p id={`${label}-error`} className="text-[10px] text-[#ed4245]">
          {error}
        </p>
      )}
    </div>
  );
});

export { Input };
export type { InputProps };
export default Input;
