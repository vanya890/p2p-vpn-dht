<<<<<<< HEAD
import { useState, useEffect, useCallback, useRef } from 'react';
=======
import { useState, useEffect, memo, useMemo } from 'react';
>>>>>>> buttery-gas-origin/buttery-gas

interface Toast {
  id: string;
  message: string;
  type: 'success' | 'error' | 'info';
}

export function useToast() {
  const [toasts, setToasts] = useState<Toast[]>([]);
  const timeoutsRef = useRef<Set<string>>(new Set());

  const addToast = useCallback((message: string, type: Toast['type'] = 'info') => {
    const id = Date.now().toString();
    setToasts((prev) => [...prev, { id, message, type }]);
    
    const timeoutId = setTimeout(() => {
      removeToast(id);
      timeoutsRef.current.delete(id);
    }, 3000);
    
    timeoutsRef.current.add(id);
  }, []);

  const removeToast = useCallback((id: string) => {
    setToasts((prev) => prev.filter((t) => t.id !== id));
    timeoutsRef.current.delete(id);
  }, []);

  useEffect(() => {
    return () => {
      timeoutsRef.current.forEach(timeoutId => clearTimeout(timeoutId));
      timeoutsRef.current.clear();
    };
  }, []);

  return { toasts, addToast, removeToast };
}

function ToastContainer({ toasts }: { toasts: Toast[] }) {
  const sortedToasts = useMemo(() => {
    if (!toasts) return [];
    return toasts;
  }, [toasts]);

  return (
    <div className="fixed bottom-4 right-4 z-[200] flex flex-col gap-2 pointer-events-none">
      {sortedToasts.map((toast) => (
        <div
          key={toast.id}
          role="alert"
          className={`
            pointer-events-auto flex items-center gap-3 px-4 py-3 rounded-lg shadow-lg
            transform transition-all duration-300 animate-in slide-in-from-right
            ${toast.type === 'success' ? 'bg-[#23a55a]/90 text-white' : ''}
            ${toast.type === 'error' ? 'bg-[#ed4245]/90 text-white' : ''}
            ${toast.type === 'info' ? 'bg-[#5865f2]/90 text-white' : ''}
          `}
        >
          <span className="text-sm font-medium">{toast.message}</span>
        </div>
      ))}
    </div>
  );
}

export default memo(ToastContainer);
