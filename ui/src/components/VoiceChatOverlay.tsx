import { useState, useEffect, useRef, useCallback } from 'react';
import { Mic, MicOff, Volume2, VolumeX, PhoneOff, Users, Settings2, X } from 'lucide-react';
import { useVoiceChat } from '../hooks/useVoiceChat';
import type { Peer } from '../types';

interface VoiceChatOverlayProps {
  peers: Peer[];
  onClose: () => void;
  isOpen: boolean;
}

export default function VoiceChatOverlay({ peers, onClose, isOpen }: VoiceChatOverlayProps) {
  const {
    localStream,
    remoteStreams,
    isMicActive,
    isSpeakerActive,
    isCallActive,
    peersInCall,
    volume,
    startCall,
    endCall,
    toggleMic,
    toggleSpeaker,
    setCallVolume,
    requestMicAccess
  } = useVoiceChat();
  
  const [isSettingsOpen, setIsSettingsOpen] = useState(false);
  const [permissionRequested, setPermissionRequested] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const audioRef = useRef<HTMLAudioElement | null>(null);

  useEffect(() => {
    if (isOpen && !permissionRequested) {
      requestMicAccess().then(() => {
        setPermissionRequested(true);
      }).catch(err => {
        setError('Microphone access denied');
      });
    }
  }, [isOpen, permissionRequested, requestMicAccess]);

  useEffect(() => {
    if (remoteStreams.size > 0 && audioRef.current) {
      const peerIds = Array.from(remoteStreams.keys());
      if (peerIds.length > 0) {
        const audio = new Audio();
        const stream = remoteStreams.get(peerIds[0]);
        if (stream) {
          audio.srcObject = stream;
          audio.volume = volume;
          audio.muted = !isSpeakerActive;
          audio.play().catch(() => {});
          audioRef.current = audio;
        }
      }
    }
  }, [remoteStreams, volume, isSpeakerActive]);

  const handlePeerSelect = useCallback((peerId: string) => {
    if (isCallActive && peersInCall.includes(peerId)) {
      endCall();
    } else {
      startCall(peerId);
    }
  }, [isCallActive, peersInCall, startCall, endCall]);

  const formatVolume = (val: number) => Math.round(val * 100);

  if (!isOpen) return null;

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 backdrop-blur-sm" onClick={onClose}>
      <div 
        className="bg-[#1e1f22] rounded-xl w-[400px] max-h-[90vh] overflow-hidden flex flex-col shadow-2xl"
        onClick={e => e.stopPropagation()}
      >
        <div className="p-4 border-b border-white/5 flex items-center justify-between bg-[#2b2d31]">
          <div className="flex items-center gap-2">
            <Users className="text-blue-400" size={20} />
            <h2 className="text-white font-semibold">Голосовой чат</h2>
          </div>
          <button onClick={onClose} className="text-gray-400 hover:text-white transition-colors">
            <X size={20} />
          </button>
        </div>

        <div className="p-4 overflow-y-auto flex-1">
          {error && (
            <div className="mb-4 p-3 bg-red-500/10 border border-red-500/20 rounded-lg">
              <p className="text-red-400 text-sm">{error}</p>
            </div>
          )}

          <div className="mb-6">
            <h3 className="text-gray-400 text-xs font-semibold uppercase tracking-wider mb-3">Локальный аудио-девайс</h3>
            <div className="flex items-center justify-between p-3 bg-[#1e1f22] rounded-lg border border-white/5">
              <div className="flex items-center gap-3">
                {isMicActive ? (
                  <Mic className="text-green-400" size={20} />
                ) : (
                  <MicOff className="text-gray-500" size={20} />
                )}
                <div>
                  <p className="text-white text-sm font-medium">Микрофон</p>
                  <p className="text-gray-500 text-xs">
                    {isMicActive ? 'Активен' : 'Выключен'}
                  </p>
                </div>
              </div>
              <button
                onClick={toggleMic}
                className={`p-2 rounded-lg transition-colors ${isMicActive ? 'bg-green-500/20 text-green-400 hover:bg-green-500/30' : 'bg-gray-700 text-gray-400 hover:bg-gray-600'}`}
              >
                {isMicActive ? <Mic size={18} /> : <MicOff size={18} />}
              </button>
            </div>
          </div>

          <div className="mb-6">
            <h3 className="text-gray-400 text-xs font-semibold uppercase tracking-wider mb-3">Партнеры</h3>
            <div className="space-y-2">
              {peers.map(peer => (
                <div
                  key={peer.id}
                  onClick={() => handlePeerSelect(peer.id)}
                  className={`flex items-center justify-between p-3 rounded-lg border transition-all cursor-pointer ${
                    peersInCall.includes(peer.id)
                      ? 'bg-blue-500/20 border-blue-500/30'
                      : 'bg-[#1e1f22] border-white/5 hover:bg-[#2b2d31]'
                  }`}
                >
                  <div className="flex items-center gap-3">
                    <div className={`w-8 h-8 rounded-full flex items-center justify-center text-white text-xs font-bold ${
                      peersInCall.includes(peer.id) ? 'bg-blue-500' : 'bg-gray-600'
                    }`}>
                      {peer.name.charAt(0).toUpperCase()}
                    </div>
                    <div>
                      <p className="text-white text-sm font-medium">{peer.name}</p>
                      <p className="text-gray-500 text-xs">
                        {peer.virtualIp} • {peer.status === 'connected' ? 'Онлайн' : 'Оффлайн'}
                      </p>
                    </div>
                  </div>
                  {peersInCall.includes(peer.id) ? (
                    <PhoneOff className="text-red-400" size={18} />
                  ) : (
                    <div className="w-6 h-6 rounded-full border-2 border-white/20 flex items-center justify-center">
                      <div className="w-2 h-2 bg-blue-500 rounded-full" />
                    </div>
                  )}
                </div>
              ))}

              {peers.length === 0 && (
                <div className="text-center py-8 text-gray-500">
                  <p className="text-sm">Нет доступных пиров</p>
                </div>
              )}
            </div>
          </div>

          {isCallActive && (
            <div className="mb-6">
              <h3 className="text-gray-400 text-xs font-semibold uppercase tracking-wider mb-3">Управление вызовом</h3>
              <div className="flex items-center gap-3 p-3 bg-[#1e1f22] rounded-lg border border-white/5">
                <div className="flex-1">
                  <div className="flex items-center gap-2 mb-2">
                    <Volume2 className="text-gray-400" size={16} />
                    <span className="text-white text-xs">Громкость: {formatVolume(volume)}%</span>
                  </div>
                  <input
                    type="range"
                    min="0"
                    max="1"
                    step="0.01"
                    value={volume}
                    onChange={e => setCallVolume(parseFloat(e.target.value))}
                    className="w-full h-1 bg-gray-700 rounded-lg appearance-none cursor-pointer [&::-webkit-slider-thumb]:appearance-none [&::-webkit-slider-thumb]:w-3 [&::-webkit-slider-thumb]:h-3 [&::-webkit-slider-thumb]:rounded-full [&::-webkit-slider-thumb]:bg-blue-500 hover:[&::-webkit-slider-thumb]:bg-blue-400"
                  />
                </div>
                <button
                  onClick={toggleSpeaker}
                  className={`p-3 rounded-lg transition-colors ${isSpeakerActive ? 'bg-green-500/20 text-green-400 hover:bg-green-500/30' : 'bg-gray-700 text-gray-400 hover:bg-gray-600'}`}
                >
                  {isSpeakerActive ? <Volume2 size={20} /> : <VolumeX size={20} />}
                </button>
              </div>
            </div>
          )}
        </div>

        {isCallActive && (
          <div className="p-4 border-t border-white/5 bg-[#2b2d31]">
            <button
              onClick={endCall}
              className="w-full py-3 bg-red-500 hover:bg-red-600 text-white rounded-lg font-medium transition-colors flex items-center justify-center gap-2"
            >
              <PhoneOff size={18} />
              Завершить вызов
            </button>
          </div>
        )}

        <div className="px-4 py-3 border-t border-white/5 bg-[#2b2d31]">
          <div className="flex items-center justify-between text-xs text-gray-500">
            <span>{peersInCall.length} активный вызов{peersInCall.length !== 1 ? 'а' : ''}</span>
            <button
              onClick={() => setIsSettingsOpen(!isSettingsOpen)}
              className={`hover:text-white transition-colors ${isSettingsOpen ? 'text-blue-400' : ''}`}
            >
              <Settings2 size={14} />
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}
