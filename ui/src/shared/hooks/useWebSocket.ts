import { useCallback, useRef, useEffect, useState } from 'react';
import { createWebSocket, isWebSocketOpen, sendMessage } from '../utils/websocket';

export interface ConnectionStatus {
  connected: boolean;
  reconnectAttempt: number;
}

export interface WebSocketHook {
  ws: WebSocket | null;
  status: ConnectionStatus;
  connect: () => void;
  close: () => void;
  send: (action: string, data?: Record<string, unknown>) => void;
  pendingCount: number;
}

export function useWebSocket(url: string, autoConnect: boolean = true): WebSocketHook {
  const wsRef = useRef<WebSocket | null>(null);
  const reconnectTimer = useRef<number | undefined>(undefined);
  const reconnectAttemptRef = useRef(0);
  const pendingMessagesRef = useRef<Array<{ action: string; data?: Record<string, unknown> }>>([]);

  const [status, setStatus] = useState<ConnectionStatus>({
    connected: false,
    reconnectAttempt: 0,
  });

  const connect = useCallback(() => {
    if (wsRef.current?.readyState === WebSocket.OPEN) return;

    try {
      const ws = createWebSocket(url);
      wsRef.current = ws;

      ws.onopen = () => {
        setStatus({ connected: true, reconnectAttempt: 0 });
        reconnectAttemptRef.current = 0;
        flushPending();
      };

      ws.onclose = () => {
        setStatus({ connected: false, reconnectAttempt: reconnectAttemptRef.current });
        reconnectTimer.current = window.setTimeout(
          connect,
          Math.min(3000 * Math.pow(2, reconnectAttemptRef.current), 30000)
        );
        reconnectAttemptRef.current++;
      };

      ws.onerror = () => {
        ws.close();
      };
    } catch {
      reconnectTimer.current = window.setTimeout(connect, 3000);
    }
  }, [url]);

  const close = useCallback(() => {
    if (wsRef.current) {
      wsRef.current.close();
      wsRef.current = null;
    }
    if (reconnectTimer.current) {
      clearTimeout(reconnectTimer.current);
      reconnectTimer.current = undefined;
    }
    setStatus({ connected: false, reconnectAttempt: 0 });
  }, []);

  const send = useCallback((action: string, data?: Record<string, unknown>) => {
    if (isWebSocketOpen(wsRef.current)) {
      sendMessage(wsRef.current, { action, ...data });
    } else {
      pendingMessagesRef.current.push({ action, data });
    }
  }, []);

  const flushPending = useCallback(() => {
    if (!isWebSocketOpen(wsRef.current)) return;
    while (pendingMessagesRef.current.length > 0) {
      const msg = pendingMessagesRef.current.shift()!;
      sendMessage(wsRef.current, { action: msg.action, ...msg.data });
    }
  }, []);

  useEffect(() => {
    if (autoConnect) {
      connect();
    }
    return () => {
      close();
      pendingMessagesRef.current = [];
    };
  }, [autoConnect, connect, close]);

  return {
    ws: wsRef.current,
    status,
    connect,
    close,
    send,
    pendingCount: pendingMessagesRef.current.length,
  };
}

export default useWebSocket;
