export const COLORS = {
  primary: '#5865f2',
  primaryDark: '#4752c4',
  success: '#23a55a',
  danger: '#ed4245',
  warning: '#f0b232',
  info: '#57f287',
  background: '#313338',
  surface: '#2b2d31',
  surfaceDark: '#1e1f22',
  border: '#1f2023',
  text: '#ffffff',
  textSecondary: '#b9bbbe',
  textMuted: '#6e767d',
  textLink: '#00aff4',
  code: '#e9a040',
};

export const SPACING = {
  xs: '0.25rem',
  sm: '0.5rem',
  base: '1rem',
  lg: '1.5rem',
  xl: '2rem',
  '2xl': '3rem',
  '3xl': '4rem',
};

export const TYPOGRAPHY = {
  h1: 'text-3xl font-bold',
  h2: 'text-2xl font-semibold',
  h3: 'text-xl font-medium',
  body: 'text-[15px]',
  caption: 'text-xs',
  code: 'text-[13px] font-mono',
};

export const SIZES = {
  icon: {
    xs: 12,
    sm: 14,
    md: 16,
    lg: 20,
    xl: 24,
  },
  avatar: {
    xs: 32,
    sm: 40,
    md: 48,
    lg: 64,
    xl: 80,
  },
  button: {
    sm: 'px-3 py-1.5 text-xs',
    md: 'px-4 py-2 text-sm',
    lg: 'px-6 py-3 text-base',
  },
};

export const SHADOWS = {
  sm: 'shadow-sm',
  md: 'shadow-md',
  lg: 'shadow-lg',
  xl: 'shadow-xl',
  '2xl': 'shadow-2xl',
};

export const ANIMATION_DURATION = {
  fast: 200,
  normal: 300,
  slow: 500,
};

export const ANIMATION_CLASSES = {
  fast: `duration-[${ANIMATION_DURATION.fast}ms]`,
  normal: `duration-[${ANIMATION_DURATION.normal}ms]`,
  slow: `duration-[${ANIMATION_DURATION.slow}ms]`,
};

export const ANIMATION_KEYFRAMES = {
  fadeIn: 'animate-in fade-in duration-300',
  fadeInSlow: 'animate-in fade-in duration-500',
  slideInRight: 'animate-in slide-in-from-right-4 duration-300',
  slideInLeft: 'animate-in slide-in-from-left-4 duration-300',
  zoomIn: 'animate-in zoom-in-95 duration-300',
  popIn: 'animate-in zoom-in-90 fade-in duration-200',
};

export function getDurationClass(duration: keyof typeof ANIMATION_DURATION): string {
  return ANIMATION_CLASSES[duration];
}

export function getDurationValue(duration: keyof typeof ANIMATION_DURATION): number {
  return ANIMATION_DURATION[duration];
}

export function getAnimationKeyframe(animate: keyof typeof ANIMATION_KEYFRAMES): string {
  return ANIMATION_KEYFRAMES[animate];
}
