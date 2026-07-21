import { cn } from './cn';
import { memo } from 'react';
import { ANIMATION_CLASSES } from './tokens';

interface ButtonProps extends React.ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: 'primary' | 'secondary' | 'danger' | 'ghost';
  size?: 'sm' | 'md' | 'lg';
  animate?: boolean;
}

const Button = memo(function Button({ children, variant = 'primary', size = 'md', disabled = false, className, animate = true, ...props }: ButtonProps) {
  const baseStyles = 'inline-flex items-center justify-center font-medium transition-all duration-200 focus:outline-none focus:ring-2 focus:ring-offset-2 focus:ring-offset-[#313338] rounded-lg';
  
  const variants = {
    primary: 'bg-[#5865f2] text-white hover:bg-[#4752c4] focus:ring-[#5865f2] hover:shadow-lg hover:shadow-[#5865f2]/20 active:scale-95',
    secondary: 'bg-white/5 text-gray-300 hover:bg-white/10 border border-white/10 focus:ring-gray-500 active:scale-95',
    danger: 'bg-[#ed4245]/10 text-[#ed4245] hover:bg-[#ed4245]/20 focus:ring-[#ed4245] active:scale-95',
    ghost: 'text-gray-400 hover:text-gray-200 hover:bg-white/5 active:scale-95',
  };
  
  const sizes = {
    sm: 'px-3 py-1.5 text-xs',
    md: 'px-4 py-2 text-sm',
    lg: 'px-6 py-3 text-base',
  };

  return (
    <button
      className={cn(
        baseStyles,
        variants[variant],
        sizes[size],
        animate ? ANIMATION_CLASSES.fast : '',
        disabled ? 'opacity-50 cursor-not-allowed' : '',
        className
      )}
      disabled={disabled}
      {...props}
    >
      {children}
    </button>
  );
});

export { Button };
export type { ButtonProps };
export default Button;
