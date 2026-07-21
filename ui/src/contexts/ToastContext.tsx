import { createContext, useContext, useState, useCallback, useMemo, useEffect, useRef, type ReactNode } from 'react';

export type ToastLevel = 'success' | 'error' | 'warning' | 'info' | 'debug';
export type ToastPosition = 'bottom-right' | 'bottom-left' | 'top-right' | 'top-left';

export interface Toast {
  id: string;
  message: string;
  level: ToastLevel;
  timeoutId: number | null;
  type?: ToastLevel;
}

export interface ToastContextType {
  toasts: Toast[];
  addToast: (message: string, level?: ToastLevel, duration?: number) => void;
  removeToast: (id: string) => void;
  clearToasts: () => void;
  position: ToastPosition;
  setPosition: (position: ToastPosition) => void;
}

export interface ToastProviderProps {
  children: ReactNode;
  position?: ToastPosition;
  maxToasts?: number;
  defaultDuration?: number;
}

const ToastContext = createContext<ToastContextType | undefined>(undefined);

export function ToastProvider({ 
  children, 
  position = 'bottom-right',
  maxToasts = 5,
  defaultDuration = 4000
}: ToastProviderProps) {
  const [toasts, setToasts] = useState<Toast[]>([]);
  const [positionState, setPositionState] = useState<ToastPosition>(position);
  const timeoutsRef = useRef<Map<string, number>>(new Map());
  const idCounterRef = useRef(0);

  const addToast = useCallback((message: string, level: ToastLevel = 'info', duration: number = defaultDuration) => {
    const id = `toast-${idCounterRef.current++}`;
    const timeoutId = window.setTimeout(() => {
      removeToast(id);
    }, duration);

    timeoutsRef.current.set(id, timeoutId);

    setToasts(prev => {
      const filtered = prev.filter(t => t.level !== 'debug');
      if (filtered.length >= maxToasts) {
        const oldest = filtered.shift();
        if (oldest && timeoutsRef.current.has(oldest.id)) {
          window.clearTimeout(timeoutsRef.current.get(oldest.id)!);
          timeoutsRef.current.delete(oldest.id);
        }
        filtered.push({ id, message, level, timeoutId });
        return filtered;
      }
      return [...filtered, { id, message, level, timeoutId }];
    });
  }, [maxToasts, defaultDuration]);

  const removeToast = useCallback((id: string) => {
    const timeoutId = timeoutsRef.current.get(id);
    if (timeoutId) {
      window.clearTimeout(timeoutId);
      timeoutsRef.current.delete(id);
    }

    setToasts(prev => prev.filter(t => t.id !== id));
  }, []);

  const clearToasts = useCallback(() => {
    timeoutsRef.current.forEach(timeoutId => clearTimeout(timeoutId));
    timeoutsRef.current.clear();
    setToasts([]);
  }, []);

  const positionClasses = useMemo(() => {
    switch (positionState) {
      case 'bottom-right':
        return 'bottom-4 right-4';
      case 'bottom-left':
        return 'bottom-4 left-4';
      case 'top-right':
        return 'top-4 right-4';
      case 'top-left':
        return 'top-4 left-4';
    }
  }, [positionState]);

  const levelStyles = useMemo(() => ({
    success: 'bg-green-500/90 text-white',
    error: 'bg-red-500/90 text-white',
    warning: 'bg-yellow-500/90 text-black',
    info: 'bg-blue-500/90 text-white',
    debug: 'bg-gray-500/90 text-white',
  }), []);

  useEffect(() => {
    return () => {
      timeoutsRef.current.forEach(timeoutId => window.clearTimeout(timeoutId));
      timeoutsRef.current.clear();
    };
  }, []);

  return (
    <ToastContext.Provider
      value={{
        toasts,
        addToast,
        removeToast,
        clearToasts,
        position: positionState,
        setPosition: setPositionState,
      }}
    >
      {children}
      <div className={`fixed z-[200] flex flex-col gap-2 pointer-events-none transition-all duration-300 ${positionClasses}`}>
        {toasts.map((toast) => (
          <div
            key={toast.id}
            role="alert"
            className={`
              pointer-events-auto flex items-center gap-3 px-4 py-3 rounded-lg shadow-lg
              transform transition-all duration-300 animate-in slide-in-from-right
              ${levelStyles[toast.level]}
            `}
            onClick={() => removeToast(toast.id)}
          >
            {toast.level === 'success' && <span className="text-lg">✓</span>}
            {toast.level === 'error' && <span className="text-lg">✕</span>}
            {toast.level === 'warning' && <span className="text-lg">⚠</span>}
            {toast.level === 'info' && <span className="text-lg">ℹ</span>}
            <span className="text-sm font-medium max-w-xs">{toast.message}</span>
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  );
}
export function useToast() {
  const context = useContext(ToastContext);
  if (!context) {
    throw new Error('useToast must be used within a ToastProvider');
  }
  return context;
}
