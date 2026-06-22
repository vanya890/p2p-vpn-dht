import type { Peer } from '../types';

interface MembersPanelProps {
  peers: Peer[];
  myName: string;
}

function getAvatarColor(name: string) {
  const colors = ['#5865f2', '#eb459e', '#fee75c', '#57f287', '#ed4245', '#f47b67', '#e9a040'];
  let hash = 0;
  for (let i = 0; i < name.length; i++) hash = name.charCodeAt(i) + ((hash << 5) - hash);
  return colors[Math.abs(hash) % colors.length];
}

function StatusDot({ status }: { status: string }) {
  const color = status === 'connected' ? '#23a55a' : status === 'connecting' ? '#f0b232' : '#80848e';
  return (
    <div className="absolute -bottom-0.5 -right-0.5 w-3.5 h-3.5 rounded-full border-[2.5px] border-[#2b2d31]" style={{ backgroundColor: color }} />
  );
}

export default function MembersPanel({ peers, myName }: MembersPanelProps) {
  const online = [myName, ...peers.filter(p => p.status === 'connected').map(p => p.name)];
  const offline = peers.filter(p => p.status !== 'connected').map(p => p.name);

  return (
    <div className="w-60 bg-[#2b2d31] flex-shrink-0 flex flex-col overflow-y-auto">
      {/* Online section */}
      <div className="px-4 pt-6 pb-1">
        <span className="text-[11px] font-bold uppercase tracking-wide text-gray-500">
          Online — {online.length}
        </span>
      </div>

      {online.map(name => (
        <div key={name} className="flex items-center gap-3 px-2 py-1.5 mx-2 rounded hover:bg-[#35373c] cursor-pointer transition-colors">
          <div className="relative flex-shrink-0">
            <div
              className="w-8 h-8 rounded-full flex items-center justify-center text-white text-xs font-bold"
              style={{ backgroundColor: getAvatarColor(name) }}
            >
              {name.charAt(0).toUpperCase()}
            </div>
            <StatusDot status="connected" />
          </div>
          <span className="text-gray-300 text-sm truncate">{name}</span>
        </div>
      ))}

      {/* Offline section */}
      {offline.length > 0 && (
        <>
          <div className="px-4 pt-4 pb-1">
            <span className="text-[11px] font-bold uppercase tracking-wide text-gray-500">
              Offline — {offline.length}
            </span>
          </div>

          {offline.map(name => (
            <div key={name} className="flex items-center gap-3 px-2 py-1.5 mx-2 rounded hover:bg-[#35373c] cursor-pointer transition-colors opacity-40">
              <div className="relative flex-shrink-0">
                <div
                  className="w-8 h-8 rounded-full flex items-center justify-center text-white text-xs font-bold"
                  style={{ backgroundColor: getAvatarColor(name) }}
                >
                  {name.charAt(0).toUpperCase()}
                </div>
                <StatusDot status="disconnected" />
              </div>
              <span className="text-gray-300 text-sm truncate">{name}</span>
            </div>
          ))}
        </>
      )}
    </div>
  );
}
