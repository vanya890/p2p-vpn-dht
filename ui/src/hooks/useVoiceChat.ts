import { useState, useEffect, useCallback, useRef } from 'react';
import { Peer } from '../types';

const WS_URL = 'ws://127.0.0.1:8765';

interface VoiceChatState {
  localStream: MediaStream | null;
  remoteStreams: Map<string, MediaStream>;
  isMicActive: boolean;
  isSpeakerActive: boolean;
  isCallActive: boolean;
  selectedPeer: string | null;
  peersInCall: string[];
  volume: number;
  audioContext: AudioContext | null;
  gainNode: GainNode | null;
}

export function useVoiceChat() {
  const [localStream, setLocalStream] = useState<MediaStream | null>(null);
  const [remoteStreams, setRemoteStreams] = useState<Map<string, MediaStream>>(new Map());
  const [isMicActive, setIsMicActive] = useState(false);
  const [isSpeakerActive, setIsSpeakerActive] = useState(true);
  const [isCallActive, setIsCallActive] = useState(false);
  const [selectedPeer, setSelectedPeer] = useState<string | null>(null);
  const [peersInCall, setPeersInCall] = useState<string[]>([]);
  const [volume, setVolume] = useState(1);
  const [audioContext, setAudioContext] = useState<AudioContext | null>(null);
  const [gainNode, setGainNode] = useState<GainNode | null>(null);
  
  const wsRef = useRef<WebSocket | null>(null);
  const peerConnections = useRef<Map<string, RTCPeerConnection>>(new Map());
  const mediaStreamRef = useRef<MediaStream | null>(null);
  const audioElementRef = useRef<HTMLAudioElement | null>(null);

  const initializeAudio = useCallback(async () => {
    if (audioContext) {
      audioContext.close();
    }
    
    try {
      const ctx = new (window.AudioContext || (window as any).webkitAudioContext)();
      const gain = ctx.createGain();
      gain.gain.value = volume;
      gain.connect(ctx.destination);
      
      setAudioContext(ctx);
      setGainNode(gain);
    } catch (err) {
      console.error('Audio initialization failed:', err);
    }
  }, [volume]);

  const requestMicAccess = useCallback(async () => {
    try {
      const stream = await navigator.mediaDevices.getUserMedia({ 
        audio: {
          echoCancellation: true,
          noiseSuppression: true,
          autoGainControl: true,
          sampleRate: 48000,
          channelCount: 1
        },
        video: false
      });
      
      if (mediaStreamRef.current) {
        mediaStreamRef.current.getTracks().forEach(track => track.stop());
      }
      
      mediaStreamRef.current = stream;
      setLocalStream(stream);
      setIsMicActive(true);
      
      if (audioContext) {
        audioContext.close();
      }
      
      const ctx = new (window.AudioContext || (window as any).webkitAudioContext)();
      const gain = ctx.createGain();
      gain.gain.value = volume;
      gain.connect(ctx.destination);
      setAudioContext(ctx);
      setGainNode(gain);
      
      return stream;
    } catch (err) {
      console.error('Mic access denied:', err);
      return null;
    }
  }, [volume]);

  const createPeerConnection = useCallback(async (peerId: string) => {
    const pc = new RTCPeerConnection({
      iceServers: [
        { urls: ['stun:stun.l.google.com:19302', 'stun:stun1.l.google.com:19302'] },
        { urls: ['turn:global.turn.twilio.com:3478?transport=udp'], 
          username: import.meta.env.VITE_TWILIO_USERNAME ?? '', 
          credential: import.meta.env.VITE_TWILIO_CREDENTIAL ?? '' }
      ]
    });

    if (mediaStreamRef.current) {
      mediaStreamRef.current.getTracks().forEach(track => {
        pc.addTrack(track, mediaStreamRef.current!);
      });
    }

    pc.onicecandidate = (event) => {
      if (event.candidate && wsRef.current?.readyState === WebSocket.OPEN) {
        wsRef.current.send(JSON.stringify({
          action: 'voice_ice_candidate',
          data: { peerId, candidate: event.candidate }
        }));
      }
    };

    pc.ontrack = (event) => {
      if (event.streams.length > 0) {
        const stream = event.streams[0];
        setRemoteStreams(prev => {
          const newMap = new Map(prev);
          newMap.set(peerId, stream);
          return newMap;
        });
      }
    };

    pc.onconnectionstatechange = () => {
      if (pc.connectionState === 'connected') {
        setPeersInCall(prev => {
          if (prev.includes(peerId)) return prev;
          return [...prev, peerId];
        });
        setIsCallActive(true);
      } else if (pc.connectionState === 'disconnected' || pc.connectionState === 'failed') {
        setPeersInCall(prev => prev.filter(id => id !== peerId));
        setRemoteStreams(prev => {
          const newMap = new Map(prev);
          newMap.delete(peerId);
          return newMap;
        });
      }
    };

    peerConnections.current.set(peerId, pc);
    return pc;
  }, []);

  const offerToPeer = useCallback(async (peerId: string) => {
    try {
      const pc = peerConnections.current.get(peerId);
      if (!pc) {
        await createPeerConnection(peerId);
      }
      
      const offer = await (peerConnections.current.get(peerId)?.createOffer({
        offerToReceiveAudio: true,
        offerToReceiveVideo: false
      }) || null);
      
      if (offer) {
        await (peerConnections.current.get(peerId)?.setLocalDescription(offer) || Promise.resolve());
        
        if (wsRef.current?.readyState === WebSocket.OPEN) {
          wsRef.current.send(JSON.stringify({
            action: 'voice_offer',
            data: { peerId, offer }
          }));
        }
      }
    } catch (err) {
      console.error('Offer failed:', err);
    }
  }, [createPeerConnection]);

  const handleAnswer = useCallback(async (peerId: string, answer: RTCSessionDescriptionInit) => {
    try {
      const pc = peerConnections.current.get(peerId);
      if (pc) {
        await pc.setRemoteDescription(answer);
      }
    } catch (err) {
      console.error('Answer handling failed:', err);
    }
  }, []);

  const handleIceCandidate = useCallback((peerId: string, candidate: RTCIceCandidateInit) => {
    try {
      const pc = peerConnections.current.get(peerId);
      if (pc) {
        pc.addIceCandidate(new RTCIceCandidate(candidate));
      }
    } catch (err) {
      console.error('ICE candidate handling failed:', err);
    }
  }, []);

  const startCall = useCallback(async (peerId: string) => {
    setSelectedPeer(peerId);
    
    try {
      if (!isMicActive && mediaStreamRef.current) {
        await requestMicAccess();
      } else if (!isMicActive) {
        await requestMicAccess();
      }
      
      await offerToPeer(peerId);
    } catch (err) {
      console.error('Start call failed:', err);
      setSelectedPeer(null);
    }
  }, [isMicActive, requestMicAccess, offerToPeer]);

  const endCall = useCallback(() => {
    peerConnections.current.forEach(pc => {
      pc.getSenders().forEach(sender => sender.track?.stop());
      pc.close();
    });
    
    peerConnections.current.clear();
    setRemoteStreams(new Map());
    setSelectedPeer(null);
    setPeersInCall([]);
    setIsCallActive(false);
    
    if (mediaStreamRef.current) {
      mediaStreamRef.current.getTracks().forEach(track => track.stop());
      mediaStreamRef.current = null;
    }
    
    cleanupAudioElements();
  }, [cleanupAudioElements]);

  const toggleMic = useCallback(() => {
    if (mediaStreamRef.current) {
      const audioTrack = mediaStreamRef.current.getAudioTracks()[0];
      if (audioTrack) {
        audioTrack.enabled = !audioTrack.enabled;
        setIsMicActive(audioTrack.enabled);
      }
    }
  }, []);

  const toggleSpeaker = useCallback(() => {
    setIsSpeakerActive(prev => !prev);
  }, []);

  const setCallVolume = useCallback((newVolume: number) => {
    setVolume(newVolume);
    if (gainNode) {
      gainNode.gain.value = newVolume;
    }
  }, [gainNode]);

  const connectWebSocket = useCallback(() => {
    if (wsRef.current) {
      wsRef.current.onclose = null;
      wsRef.current.close();
    }
    
    const ws = new WebSocket(WS_URL);
    wsRef.current = ws;

    ws.onopen = () => {
      console.log('Voice chat WebSocket connected');
    };

    ws.onmessage = (event) => {
      try {
        const data = JSON.parse(event.data);
        
        if (data.action === 'voice_offer') {
          const { peerId, offer } = data.data;
          handlePeerOffer(peerId, offer);
        } else if (data.action === 'voice_answer') {
          const { peerId, answer } = data.data;
          handleAnswer(peerId, answer);
        } else if (data.action === 'voice_ice_candidate') {
          const { peerId, candidate } = data.data;
          handleIceCandidate(peerId, candidate);
        } else if (data.action === 'voice_end') {
          endCall();
        }
      } catch (err) {
        console.error('WebSocket message handling error:', err);
      }
    };

    ws.onclose = () => {
      console.log('Voice chat WebSocket disconnected');
    };

    ws.onerror = (err) => {
      console.error('Voice chat WebSocket error:', err);
    };
  }, [handleAnswer, handleIceCandidate, endCall]);

  const handlePeerOffer = useCallback(async (peerId: string, offer: RTCSessionDescriptionInit) => {
    const pc = await createPeerConnection(peerId);
    await pc.setRemoteDescription(offer);
    
    const answer = await pc.createAnswer({
      offerToReceiveAudio: true,
      offerToReceiveVideo: false
    });
    
    await pc.setLocalDescription(answer);
    
    if (wsRef.current?.readyState === WebSocket.OPEN) {
      wsRef.current.send(JSON.stringify({
        action: 'voice_answer',
        data: { peerId, answer }
      }));
    }
    
    setSelectedPeer(peerId);
    setIsCallActive(true);
  }, [createPeerConnection]);

  const cleanupAudioElements = useCallback(() => {
    if (audioElementRef.current) {
      audioElementRef.current.pause();
      audioElementRef.current.src = '';
      audioElementRef.current = null;
    }
    remoteStreams.forEach(stream => {
      stream.getTracks().forEach(track => track.stop());
    });
  }, [remoteStreams]);

  useEffect(() => {
    connectWebSocket();
    return () => {
      if (wsRef.current) {
        wsRef.current.onclose = null;
        wsRef.current.close();
      }
      endCall();
      cleanupAudioElements();
    };
  }, [connectWebSocket, endCall, cleanupAudioElements]);

  useEffect(() => {
    if (remoteStreams.size > 0 && audioContext && gainNode) {
      remoteStreams.forEach((stream, peerId) => {
        const audio = new Audio();
        audio.srcObject = stream;
        audio.volume = volume;
        audio.muted = !isSpeakerActive;
        audio.play().catch(err => {
          console.error('Audio play failed:', err);
        });
        if (audioElementRef.current) {
          audioElementRef.current.pause();
          audioElementRef.current.src = '';
        }
        audioElementRef.current = audio;
      });
    }
    return () => {
      cleanupAudioElements();
    };
  }, [remoteStreams, audioContext, gainNode, volume, isSpeakerActive, cleanupAudioElements]);

  return {
    localStream,
    remoteStreams,
    isMicActive,
    isSpeakerActive,
    isCallActive,
    selectedPeer,
    peersInCall,
    volume,
    startCall,
    endCall,
    toggleMic,
    toggleSpeaker,
    setCallVolume,
    requestMicAccess
  };
}