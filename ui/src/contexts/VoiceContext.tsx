import { createContext, useContext, useState, useCallback, useMemo, useEffect, useRef, type ReactNode } from 'react';
import type { Peer } from '../types';

export interface VoiceContextType {
  isOverlayOpen: boolean;
  openOverlay: () => void;
  closeOverlay: () => void;
  toggleOverlay: () => void;
  selectedPeer: string | null;
  selectPeer: (peerId: string | null) => void;
  activeCalls: Map<string, RTCPeerConnection>;
  addActiveCall: (peerId: string, pc: RTCPeerConnection) => void;
  removeActiveCall: (peerId: string) => void;
  hasActiveCall: (peerId?: string) => boolean;
  permissions: {
    microphone: 'granted' | 'denied' | 'prompt';
    speaker: 'granted' | 'denied' | 'prompt';
  };
  requestPermissions: () => Promise<boolean>;
  releasePermissions: () => void;
  audioDevices: {
    inputDevices: MediaDeviceInfo[];
    outputDevices: MediaDeviceInfo[];
  };
  refreshDevices: () => Promise<void>;
}

export interface VoiceProviderProps {
  children: ReactNode;
  peers: Peer[];
}

const VoiceContext = createContext<VoiceContextType | undefined>(undefined);

export function VoiceProvider({ children, peers }: VoiceProviderProps) {
  const [isOverlayOpen, setIsOverlayOpen] = useState(false);
  const [selectedPeer, setSelectedPeer] = useState<string | null>(null);
  const [activeCalls, setActiveCalls] = useState<Map<string, RTCPeerConnection>>(new Map());
  const [inputDevices, setInputDevices] = useState<MediaDeviceInfo[]>([]);
  const [outputDevices, setOutputDevices] = useState<MediaDeviceInfo[]>([]);
  const [microphonePermissions, setMicrophonePermissions] = useState<'granted' | 'denied' | 'prompt'>('prompt');
  const [speakerPermissions, setSpeakerPermissions] = useState<'granted' | 'denied' | 'prompt'>('prompt');
  const mediaStreamRef = useRef<MediaStream | null>(null);

  const openOverlay = useCallback(() => setIsOverlayOpen(true), []);
  const closeOverlay = useCallback(() => setIsOverlayOpen(false), []);
  const toggleOverlay = useCallback(() => setIsOverlayOpen(prev => !prev), []);

  const selectPeer = useCallback((peerId: string | null) => {
    setSelectedPeer(peerId);
    if (peerId === null) {
      const activeCallPeerId = Array.from(activeCalls.keys())[0];
      if (activeCallPeerId) {
        const pc = activeCalls.get(activeCallPeerId);
        if (pc) {
          pc.getSenders().forEach(sender => sender.track?.stop());
          pc.close();
        }
        setActiveCalls(prev => {
          const newMap = new Map(prev);
          newMap.delete(activeCallPeerId);
          return newMap;
        });
      }
    }
  }, [activeCalls]);

  const addActiveCall = useCallback((peerId: string, pc: RTCPeerConnection) => {
    setActiveCalls(prev => {
      const newMap = new Map(prev);
      newMap.set(peerId, pc);
      return newMap;
    });
  }, []);

  const removeActiveCall = useCallback((peerId: string) => {
    setActiveCalls(prev => {
      const pc = prev.get(peerId);
      if (pc) {
        pc.getSenders().forEach(sender => sender.track?.stop());
        pc.close();
      }
      const newMap = new Map(prev);
      newMap.delete(peerId);
      return newMap;
    });
  }, []);

  const hasActiveCall = useCallback((peerId?: string) => {
    if (peerId) {
      return activeCalls.has(peerId);
    }
    return activeCalls.size > 0;
  }, [activeCalls]);

  const requestPermissions = useCallback(async (): Promise<boolean> => {
    try {
      if (!navigator.mediaDevices?.getUserMedia) {
        setMicrophonePermissions('denied');
        return false;
      }

      const stream = await navigator.mediaDevices.getUserMedia({ audio: true, video: false });
      
      if (stream) {
        if (mediaStreamRef.current) {
          mediaStreamRef.current.getTracks().forEach(track => track.stop());
        }
        mediaStreamRef.current = stream;
        setMicrophonePermissions('granted');
      }

      const devices = await navigator.mediaDevices.enumerateDevices();
      setInputDevices(devices.filter(device => device.kind === 'audioinput'));
      setOutputDevices(devices.filter(device => device.kind === 'audiooutput'));
      
      if (devices.length > 0) {
        setSpeakerPermissions('granted');
      }

      return true;
    } catch (err) {
      console.error('Failed to request permissions:', err);
      setMicrophonePermissions('denied');
      return false;
    }
  }, []);

  const releasePermissions = useCallback(() => {
    if (mediaStreamRef.current) {
      mediaStreamRef.current.getTracks().forEach(track => track.stop());
      mediaStreamRef.current = null;
    }
    setMicrophonePermissions('prompt');
    setSpeakerPermissions('prompt');
    setInputDevices([]);
    setOutputDevices([]);
  }, []);

  const refreshDevices = useCallback(async (): Promise<void> => {
    try {
      const devices = await navigator.mediaDevices.enumerateDevices();
      setInputDevices(devices.filter(device => device.kind === 'audioinput'));
      setOutputDevices(devices.filter(device => device.kind === 'audiooutput'));
    } catch (err) {
      console.error('Failed to refresh devices:', err);
    }
  }, []);

  const permissions = useMemo(() => ({
    microphone: microphonePermissions,
    speaker: speakerPermissions,
  }), [microphonePermissions, speakerPermissions]);

  useEffect(() => {
    const handleDeviceChange = (): void => {
      refreshDevices();
    };

    navigator.mediaDevices?.addEventListener('devicechange', handleDeviceChange);

    return (): void => {
      navigator.mediaDevices?.removeEventListener('devicechange', handleDeviceChange);
      
      activeCalls.forEach(pc => {
        pc.getSenders().forEach(sender => sender.track?.stop());
        pc.close();
      });
      activeCalls.clear();
      
      releasePermissions();
    };
  }, [activeCalls, refreshDevices, releasePermissions]);

  return (
    <VoiceContext.Provider
      value={{
        isOverlayOpen,
        openOverlay,
        closeOverlay,
        toggleOverlay,
        selectedPeer,
        selectPeer,
        activeCalls,
        addActiveCall,
        removeActiveCall,
        hasActiveCall,
        permissions,
        requestPermissions,
        releasePermissions,
        audioDevices: {
          inputDevices,
          outputDevices,
        },
        refreshDevices,
      }}
    >
      {children}
    </VoiceContext.Provider>
  );
}

export function useVoice() {
  const context = useContext(VoiceContext);
  if (!context) {
    throw new Error('useVoice must be used within a VoiceProvider');
  }
  return context;
}
