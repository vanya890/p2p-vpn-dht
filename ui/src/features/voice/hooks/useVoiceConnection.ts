import { useState, useEffect, useCallback, useRef } from 'react';

export interface VoiceConnectionState {
  isConnected: boolean;
  isOffering: boolean;
  peersConnected: string[];
  connectionState: RTCPeerConnectionState;
  error: string | null;
}

export interface VoiceConnectionAPI {
  connect: (peerId: string) => Promise<void>;
  disconnect: (peerId?: string) => void;
  createOffer: (peerId: string) => Promise<RTCSessionDescriptionInit | null>;
  handleAnswer: (peerId: string, answer: RTCSessionDescriptionInit) => Promise<void>;
  handleIceCandidate: (peerId: string, candidate: RTCIceCandidateInit) => Promise<void>;
  handleIncomingOffer: (peerId: string, offer: RTCSessionDescriptionInit) => Promise<void>;
  getPeerConnection: (peerId: string) => RTCPeerConnection | undefined;
  getState: () => VoiceConnectionState;
  addEventListener: (event: 'statechange' | 'track', callback: (data: any) => void) => () => void;
  setSignalingWebSocket: (ws: WebSocket | null) => void;
}

interface VoiceConnectionInternalState {
  peerConnections: Map<string, RTCPeerConnection>;
  localStream: MediaStream | null;
  remoteStreams: Map<string, MediaStream>;
  ws: WebSocket | null;
  events: {
    statechange: ((data: any) => void)[];
    track: ((data: any) => void)[];
  };
}

const WS_URL = 'ws://127.0.0.1:8765';

export function useVoiceConnection(): VoiceConnectionAPI {
  const [state, setState] = useState<VoiceConnectionState>({
    isConnected: false,
    isOffering: false,
    peersConnected: [],
    connectionState: 'new',
    error: null,
  });

  const internalState = useRef<VoiceConnectionInternalState>({
    peerConnections: new Map(),
    localStream: null,
    remoteStreams: new Map(),
    ws: null,
    events: { statechange: [], track: [] },
  });

  const initializePeerConnection = useCallback(async (peerId: string): Promise<RTCPeerConnection> => {
    try {
      if (internalState.current.peerConnections.has(peerId)) {
        return internalState.current.peerConnections.get(peerId)!;
      }

      const pc = new RTCPeerConnection({
        iceServers: [
          { urls: ['stun:stun.l.google.com:19302', 'stun:stun1.l.google.com:19302'] },
          { urls: ['turn:global.turn.twilio.com:3478?transport=udp'],
            username: import.meta.env.VITE_TWILIO_USERNAME ?? '',
            credential: import.meta.env.VITE_TWILIO_CREDENTIAL ?? '' }
        ]
      });

      internalState.current.peerConnections.set(peerId, pc);

      pc.onicecandidate = (event) => {
        if (event.candidate && internalState.current.ws?.readyState === WebSocket.OPEN) {
          internalState.current.ws.send(JSON.stringify({
            action: 'voice_ice_candidate',
            data: { peerId, candidate: event.candidate }
          }));
        }
      };

      pc.ontrack = (event) => {
        if (event.streams.length > 0) {
          const stream = event.streams[0];
          internalState.current.remoteStreams.set(peerId, stream);
          internalState.current.events.track.forEach(callback => callback({ peerId, stream }));
        }
      };

      pc.onconnectionstatechange = () => {
        const newState = pc.connectionState;
        setState(prev => ({ ...prev, connectionState: newState }));
        internalState.current.events.statechange.forEach(callback => callback({ peerId, state: newState }));

        if (newState === 'connected') {
          setState(prev => {
            if (prev.peersConnected.includes(peerId)) return prev;
            return { ...prev, peersConnected: [...prev.peersConnected, peerId], isConnected: true };
          });
        } else if (newState === 'disconnected' || newState === 'failed' || newState === 'closed') {
          setState(prev => {
            const newPeers = prev.peersConnected.filter(id => id !== peerId);
            return { ...prev, peersConnected: newPeers, isConnected: newPeers.length > 0 };
          });
          internalState.current.remoteStreams.delete(peerId);
        }
      };

      return pc;
    } catch (err) {
      setState(prev => ({ ...prev, error: err instanceof Error ? err.message : 'Failed to initialize peer connection' }));
      throw err;
    }
  }, []);

  const connect = useCallback(async (peerId: string): Promise<void> => {
    try {
      const pc = await initializePeerConnection(peerId);
      internalState.current.peerConnections.set(peerId, pc);
    } catch (err) {
      console.error('Failed to connect to peer:', err);
      throw err;
    }
  }, [initializePeerConnection]);

  const disconnect = useCallback((peerId?: string): void => {
    try {
      if (peerId) {
        const pc = internalState.current.peerConnections.get(peerId);
        if (pc) {
          pc.getSenders().forEach(sender => sender.track?.stop());
          pc.close();
          internalState.current.peerConnections.delete(peerId);
        }
        internalState.current.remoteStreams.delete(peerId);

        setState(prev => {
          const newPeers = prev.peersConnected.filter(id => id !== peerId);
          return { ...prev, peersConnected: newPeers, isConnected: newPeers.length > 0 };
        });
      } else {
        internalState.current.peerConnections.forEach(pc => {
          pc.getSenders().forEach(sender => sender.track?.stop());
          pc.close();
        });
        internalState.current.peerConnections.clear();
        internalState.current.remoteStreams.clear();
        setState(prev => ({ ...prev, isConnected: false, peersConnected: [] }));
      }
    } catch (err) {
      console.error('Failed to disconnect:', err);
    }
  }, []);

  const createOffer = useCallback(async (peerId: string): Promise<RTCSessionDescriptionInit | null> => {
    try {
      const pc = internalState.current.peerConnections.get(peerId);
      if (!pc) {
        await initializePeerConnection(peerId);
      }

      const connection = internalState.current.peerConnections.get(peerId);
      if (!connection) return null;

      const offer = await connection.createOffer({
        offerToReceiveAudio: true,
        offerToReceiveVideo: false
      });

      await connection.setLocalDescription(offer);

      if (internalState.current.ws?.readyState === WebSocket.OPEN) {
        internalState.current.ws.send(JSON.stringify({
          action: 'voice_offer',
          data: { peerId, offer }
        }));
      }

      setState(prev => ({ ...prev, isOffering: true }));
      return offer;
    } catch (err) {
      setState(prev => ({ ...prev, error: err instanceof Error ? err.message : 'Failed to create offer' }));
      console.error('Failed to create offer:', err);
      return null;
    }
  }, [initializePeerConnection]);

  const handleAnswer = useCallback(async (peerId: string, answer: RTCSessionDescriptionInit): Promise<void> => {
    try {
      const pc = internalState.current.peerConnections.get(peerId);
      if (pc) {
        await pc.setRemoteDescription(answer);
        setState(prev => ({ ...prev, isOffering: false }));
      }
    } catch (err) {
      setState(prev => ({ ...prev, error: err instanceof Error ? err.message : 'Failed to handle answer' }));
      console.error('Failed to handle answer:', err);
      throw err;
    }
  }, []);

  const handleIceCandidate = useCallback(async (peerId: string, candidate: RTCIceCandidateInit): Promise<void> => {
    try {
      const pc = internalState.current.peerConnections.get(peerId);
      if (pc) {
        await pc.addIceCandidate(new RTCIceCandidate(candidate));
      }
    } catch (err) {
      setState(prev => ({ ...prev, error: err instanceof Error ? err.message : 'Failed to handle ICE candidate' }));
      console.error('Failed to handle ICE candidate:', err);
      throw err;
    }
  }, []);

  const handleIncomingOffer = useCallback(async (peerId: string, offer: RTCSessionDescriptionInit): Promise<void> => {
    try {
      const pc = await initializePeerConnection(peerId);
      await pc.setRemoteDescription(offer);

      const answer = await pc.createAnswer({
        offerToReceiveAudio: true,
        offerToReceiveVideo: false
      });

      await pc.setLocalDescription(answer);

      if (internalState.current.ws?.readyState === WebSocket.OPEN) {
        internalState.current.ws.send(JSON.stringify({
          action: 'voice_answer',
          data: { peerId, answer }
        }));
      }

      setState(prev => ({ ...prev, peersConnected: [...prev.peersConnected, peerId], isConnected: true }));
    } catch (err) {
      setState(prev => ({ ...prev, error: err instanceof Error ? err.message : 'Failed to handle incoming offer' }));
      console.error('Failed to handle incoming offer:', err);
      throw err;
    }
  }, [initializePeerConnection]);

  const getPeerConnection = useCallback((peerId: string): RTCPeerConnection | undefined => {
    return internalState.current.peerConnections.get(peerId);
  }, []);

  const getState = useCallback((): VoiceConnectionState => {
    return state;
  }, [state]);

  const addEventListener = useCallback((event: 'statechange' | 'track', callback: (data: any) => void): (() => void) => {
    internalState.current.events[event].push(callback);
    return () => {
      internalState.current.events[event] = internalState.current.events[event].filter(cb => cb !== callback);
    };
  }, []);

  const setSignalingWebSocket = useCallback((ws: WebSocket | null): void => {
    internalState.current.ws = ws;

    if (ws) {
      ws.onmessage = (event) => {
        try {
          const data = JSON.parse(event.data);
          
          if (data.action === 'voice_offer') {
            const { peerId, offer } = data.data;
            handleIncomingOffer(peerId, offer).catch(err => {
              console.error('Error handling offer:', err);
            });
          } else if (data.action === 'voice_answer') {
            const { peerId, answer } = data.data;
            handleAnswer(peerId, answer).catch(err => {
              console.error('Error handling answer:', err);
            });
          } else if (data.action === 'voice_ice_candidate') {
            const { peerId, candidate } = data.data;
            handleIceCandidate(peerId, candidate).catch(err => {
              console.error('Error handling ICE candidate:', err);
            });
          } else if (data.action === 'voice_end') {
            disconnect();
          }
        } catch (err) {
          console.error('WebSocket message handling error:', err);
        }
      };
    }
  }, [handleIncomingOffer, handleAnswer, handleIceCandidate, disconnect]);

  useEffect(() => {
    return () => {
      disconnect();
      if (internalState.current.ws) {
        internalState.current.ws.onmessage = null;
        internalState.current.ws.onclose = null;
        internalState.current.ws.onerror = null;
        internalState.current.ws.close();
      }
      internalState.current.peerConnections.forEach(pc => {
        pc.getSenders().forEach(sender => sender.track?.stop());
        pc.close();
      });
      internalState.current.peerConnections.clear();
      internalState.current.remoteStreams.clear();
    };
  }, [disconnect]);

  return {
    connect,
    disconnect,
    createOffer,
    handleAnswer,
    handleIceCandidate,
    handleIncomingOffer,
    getPeerConnection,
    getState,
    addEventListener,
    setSignalingWebSocket,
  };
}
