export interface WebSocketMessage {
  action: string;
  [key: string]: unknown;
}

export interface WebSocketEvent {
  event: string;
  data?: Record<string, unknown>;
  [key: string]: unknown;
}

export function createWebSocket(url: string): WebSocket {
  return new WebSocket(url);
}

export function isWebSocketOpen(ws: WebSocket | null): boolean {
  return ws?.readyState === WebSocket.OPEN;
}

export function sendMessage(ws: WebSocket | null, message: WebSocketMessage): boolean {
  if (!ws || ws.readyState !== WebSocket.OPEN) return false;
  ws.send(JSON.stringify(message));
  return true;
}
