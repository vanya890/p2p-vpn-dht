import { useState, useEffect, useCallback, useRef } from 'react';

export interface AudioDeviceState {
  hasMicrophoneAccess: boolean;
  isMicrophoneEnabled: boolean;
  isSpeakerEnabled: boolean;
  volume: number;
  inputDevices: MediaDeviceInfo[];
  outputDevices: MediaDeviceInfo[];
  error: string | null;
}

export interface AudioDevicesAPI {
  requestMicrophoneAccess: () => Promise<MediaStream | null>;
  releaseMicrophoneAccess: () => void;
  toggleMicrophone: () => void;
  toggleSpeaker: () => void;
  setVolume: (volume: number) => void;
  setOutputDevice: (deviceId: string) => Promise<void>;
  getStream: () => MediaStream | null;
  isInitialized: () => boolean;
}

export interface AudioContextState {
  context: AudioContext | null;
  gainNode: GainNode | null;
  mediaStreamSource: MediaStreamAudioSourceNode | null;
}

export function useAudioDevices(): AudioDevicesAPI {
  const [state, setState] = useState<AudioDeviceState>({
    hasMicrophoneAccess: false,
    isMicrophoneEnabled: false,
    isSpeakerEnabled: true,
    volume: 1.0,
    inputDevices: [],
    outputDevices: [],
    error: null,
  });

  const audioContextRef = useRef<AudioContext | null>(null);
  const gainNodeRef = useRef<GainNode | null>(null);
  const mediaStreamRef = useRef<MediaStream | null>(null);
  const mediaStreamSourceRef = useRef<MediaStreamAudioSourceNode | null>(null);
  const destinationRef = useRef<MediaStreamAudioDestinationNode | null>(null);
  const activeStreamRef = useRef<MediaStream | null>(null);

  const initializeAudioContext = useCallback((): AudioContext => {
    if (audioContextRef.current) {
      return audioContextRef.current;
    }

    const AudioContextClass = window.AudioContext || (window as any).webkitAudioContext;
    const context = new AudioContextClass();
    
    const gainNode = context.createGain();
    gainNode.gain.value = state.volume;
    gainNode.connect(context.destination);

    audioContextRef.current = context;
    gainNodeRef.current = gainNode;

    return context;
  }, [state.volume]);

  const refreshDeviceList = useCallback(async (): Promise<void> => {
    try {
      const devices = await navigator.mediaDevices.enumerateDevices();
      const inputDevices = devices.filter(device => device.kind === 'audioinput');
      const outputDevices = devices.filter(device => device.kind === 'audiooutput');

      setState(prev => ({ ...prev, inputDevices, outputDevices }));
    } catch (err) {
      console.error('Failed to refresh device list:', err);
    }
  }, []);

  const requestMicrophoneAccess = useCallback(async (): Promise<MediaStream | null> => {
    try {
      const context = initializeAudioContext();

      if (context.state === 'suspended') {
        await context.resume();
      }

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

      if (activeStreamRef.current) {
        activeStreamRef.current.getTracks().forEach(track => track.stop());
      }

      activeStreamRef.current = stream;
      mediaStreamRef.current = stream;

      const source = context.createMediaStreamSource(stream);
      source.connect(gainNodeRef.current!);

      mediaStreamSourceRef.current = source;
      setState(prev => ({
        ...prev,
        hasMicrophoneAccess: true,
        isMicrophoneEnabled: true,
        inputDevices: prev.inputDevices
      }));

      await refreshDeviceList();

      return stream;
    } catch (err) {
      const errorMessage = err instanceof Error ? err.message : 'Microphone access denied';
      setState(prev => ({ ...prev, error: errorMessage }));
      console.error('Microphone access failed:', err);
      return null;
    }
  }, [initializeAudioContext, refreshDeviceList]);

  const releaseMicrophoneAccess = useCallback((): void => {
    if (activeStreamRef.current) {
      activeStreamRef.current.getTracks().forEach(track => track.stop());
      activeStreamRef.current = null;
    }

    if (mediaStreamSourceRef.current) {
      mediaStreamSourceRef.current.disconnect();
      mediaStreamSourceRef.current = null;
    }

    mediaStreamRef.current = null;
    setState(prev => ({
      ...prev,
      hasMicrophoneAccess: false,
      isMicrophoneEnabled: false
    }));
  }, []);

  const toggleMicrophone = useCallback((): void => {
    if (activeStreamRef.current) {
      const audioTrack = activeStreamRef.current.getAudioTracks()[0];
      if (audioTrack) {
        audioTrack.enabled = !audioTrack.enabled;
        setState(prev => ({ ...prev, isMicrophoneEnabled: audioTrack.enabled }));
      }
    }
  }, []);

  const toggleSpeaker = useCallback((): void => {
    setState(prev => ({ ...prev, isSpeakerEnabled: !prev.isSpeakerEnabled }));
  }, []);

  const setVolume = useCallback((volume: number): void => {
    const clampedVolume = Math.max(0, Math.min(1, volume));
    setState(prev => ({ ...prev, volume: clampedVolume }));

    if (gainNodeRef.current) {
      gainNodeRef.current.gain.value = clampedVolume;
    }

    if (destinationRef.current) {
      destinationRef.current.gain.value = clampedVolume;
    }
  }, []);

  const setOutputDevice = useCallback(async (deviceId: string): Promise<void> => {
    try {
      const audioElements = document.querySelectorAll('audio');
      audioElements.forEach(element => {
        if ('setSinkId' in element) {
          (element as HTMLAudioElement).setSinkId(deviceId).catch(err => {
            console.error('Failed to set output device:', err);
          });
        }
      });
    } catch (err) {
      console.error('Failed to set output device:', err);
    }
  }, []);

  const getStream = useCallback((): MediaStream | null => {
    return mediaStreamRef.current;
  }, []);

  const isInitialized = useCallback((): boolean => {
    return state.hasMicrophoneAccess && mediaStreamRef.current !== null;
  }, [state.hasMicrophoneAccess]);

  useEffect(() => {
    refreshDeviceList();

    const handleDeviceChange = (): void => {
      refreshDeviceList();
    };

    navigator.mediaDevices.addEventListener('devicechange', handleDeviceChange);

    return (): void => {
      navigator.mediaDevices.removeEventListener('devicechange', handleDeviceChange);
      releaseMicrophoneAccess();
      
      if (audioContextRef.current) {
        audioContextRef.current.close();
        audioContextRef.current = null;
      }
      gainNodeRef.current = null;
      mediaStreamSourceRef.current = null;
      destinationRef.current = null;
    };
  }, [refreshDeviceList, releaseMicrophoneAccess]);

  return {
    requestMicrophoneAccess,
    releaseMicrophoneAccess,
    toggleMicrophone,
    toggleSpeaker,
    setVolume,
    setOutputDevice,
    getStream,
    isInitialized
  };
}
