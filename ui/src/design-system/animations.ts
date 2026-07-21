import { ANIMATION_DURATION } from './tokens';

/**
 * Animation duration system for the p2p-vpn-dht UI
 * 
 * Duration categories:
 * - fast (200ms): Small, subtle interactions
 * - normal (300ms): Typical state changes
 * - slow (500ms): Significant layout transitions
 */

export const ANIMATION_CLASSES = {
  fast: `duration-[${ANIMATION_DURATION.fast}ms]`,
  normal: `duration-[${ANIMATION_DURATION.normal}ms]`,
  slow: `duration-[${ANIMATION_DURATION.slow}ms]`,
};

export function getDurationClass(duration: keyof typeof ANIMATION_DURATION): string {
  return ANIMATION_CLASSES[duration];
}

export function getDurationValue(duration: keyof typeof ANIMATION_DURATION): number {
  return ANIMATION_DURATION[duration];
}
