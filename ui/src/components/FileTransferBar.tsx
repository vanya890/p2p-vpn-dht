interface TransferInfo {
  id: string;
  fileName: string;
  fileSize: number;
  bytesTransferred: number;
  progress: number;
  status: string;
  targetIp: string;
}

import { memo, useMemo } from 'react';
import { ANIMATION_KEYFRAMES } from '../design-system/tokens';

interface FileTransferBarProps {
  transfers: TransferInfo[];
}

function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  if (bytes < 1024 * 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  return `${(bytes / (1024 * 1024 * 1024)).toFixed(1)} GB`;
}

function getStatusColor(status: string) {
  switch (status) {
    case 'Sending': return '#5865f2';
    case 'Receiving': return '#57f287';
    case 'Completed': return '#23a55a';
    case 'Failed': return '#ed4245';
    default: return '#80848e';
  }
}

function FileTransferBar({ transfers }: FileTransferBarProps) {
  const sortedTransfers = useMemo(() => {
    if (!transfers) return [];
    return transfers.sort((a, b) => b.bytesTransferred - a.bytesTransferred);
  }, [transfers]);

  if (transfers.length === 0) return null;

  return (
    <div className="px-4 py-2 bg-[#2b2d31] border-t border-[#1f2023]">
      {sortedTransfers.map((t, index) => (
        <div key={t.id} className={`flex items-center gap-3 py-1 ${ANIMATION_KEYFRAMES.slideInRight}`} style={{ animationDelay: `${index * 100}ms` }}>
          <div className="w-5 h-5 rounded bg-[#5865f2]/20 flex items-center justify-center flex-shrink-0">
            <span className="text-[10px] text-[#5865f2] font-bold">↑</span>
          </div>
          <div className="flex-1 min-w-0">
            <div className="flex items-center justify-between mb-0.5">
              <span className="text-[11px] text-gray-300 truncate">{t.fileName}</span>
              <span className="text-[10px] text-gray-500 flex-shrink-0 ml-2">
                {formatBytes(t.bytesTransferred)} / {formatBytes(t.fileSize)}
              </span>
            </div>
            <div className="w-full h-1.5 bg-[#1e1f22] rounded-full overflow-hidden">
              <div
                className="h-full rounded-full transition-all duration-300"
                style={{
                  width: `${Math.min(t.progress, 100)}%`,
                  backgroundColor: getStatusColor(t.status),
                }}
              />
            </div>
            <div className="flex items-center justify-between mt-0.5">
              <span className="text-[9px]" style={{ color: getStatusColor(t.status) }}>{t.status}</span>
              <span className="text-[9px] text-gray-600">{Math.round(t.progress)}%</span>
            </div>
          </div>
        </div>
      ))}
    </div>
  );
}

export default memo(FileTransferBar);

export type { TransferInfo };
