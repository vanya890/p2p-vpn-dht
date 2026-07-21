/**
 * Animation Duration System
 * ==========================
 * 
 * This document describes the standardized animation duration system used in the p2p-vpn-dht UI.
 * 
 * Duration Categories
 * -------------------
 * 
 * - `fast` (200ms): Used for small, subtle interactions that should feel responsive
 *   - Button hover states
 *   - Icon transitions
 *   - Small component updates
 *   - Tooltip/tip visibility changes
 * 
 * - `normal` (300ms): Used for typical interactions and state changes
 *   - Modal/dialog open/close
 *   - Sidebar expansions/collapses
 *   - Toggle switches
 *   - Menu open/close
 *   - Input field focus states
 *   - Color/opacity transitions
 * 
 * - `slow` (500ms): Used for significant layout changes and large transitions
 *   - Page transitions
 *   - Large panel animations
 *   - Modal backdrop fade
 *   - Loading state transitions
 * 
 * Usage
 * -----
 * 
 * 1. Import the duration constant:
 *    ```typescript
 *    import { ANIMATION_DURATION } from '../design-system/tokens';
 *    ```
 * 
 * 2. Use template literals to apply durations in Tailwind classes:
 *    ```tsx
 *    className={`transition-colors duration-[${ANIMATION_DURATION.normal}]`}
 *    ```
 * 
 * 3. For helper functions, use the animations.ts module:
 *    ```typescript
 *    import { getDurationClass } from '../design-system/animations';
 *    
 *    className={getDurationClass('fast')}
 *    ```
 * 
 * Animation Best Practices
 * ------------------------
 * 
 * 1. Keep animations consistent across the application
 * 2. Use shorter durations for smaller changes
 * 3. Avoid animating layout properties when possible (use transform/opacity)
 * 4. Ensure animations complete before user interactions repeat
 * 5. Test animations on slower devices to ensure smooth performance
 * 
 * Migration Notes
 * ---------------
 * 
 * Old usage (inconsistent):
 * - `duration-200` → Now: `duration-[${ANIMATION_DURATION.fast}ms]` (fast)
 * - `duration-300` → Now: `duration-[${ANIMATION_DURATION.normal}ms]` (normal)
 * - `transition-opacity` (no duration) → Add appropriate duration class
 * 
 * Components Updated
 * ------------------
 * 
 * - Button (design-system): 200ms (fast) for hover states
 * - ServerSidebar: 200ms (fast) for all animations
 * - FileTransferBar: 300ms (normal) for progress bar
 * - Toast/ToastContainer: 300ms (normal) for slide-in
 * - SettingsModal: 200ms (fast) for avatar color scale
 * - Modal (both): 300ms (normal) for backdrop
 * - Toggle (design-system): 300ms (normal) for knob movement
 * - ChannelSidebar: 300ms (normal) for hover opacity
 * - PeerTable: 200ms (fast) for copy button, 300ms (normal) for menu
 * - MembersPanel: 300ms (normal) for tooltip
 * - Titlebar: 200ms (fast) for buttons
 * - VoiceChatOverlay: 300ms (normal) for all transitions
 * - Sidebar: 300ms (normal) for network selection
 * - NetworkHeader: 300ms (normal) for manage menu
 * - EmojiPicker: 200ms (fast) for emoji selection
 * - ErrorBoundary: 300ms (normal) for buttons
 * - ChatArea: 300ms (normal) for hover actions
 * - ContextMenu: 300ms (normal) for item transitions
 * - ActivityFeed: 300ms (normal) for expand button
 */
