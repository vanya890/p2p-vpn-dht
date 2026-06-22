namespace P2pVpnDht.Core;

public static class Constants
{
    public const string AppName = "P2P VPN";
    public const string AppDataFolder = "P2pVpnDht";

    public const int DefaultUdpPort = 9876;
    public const int DefaultUiBridgePort = 8765;
    public const int DefaultLanBroadcastPort = 12480;
    public const int DefaultStunPort = 3478;

    public const int UdpBufferSize = 2 * 1024 * 1024;
    public const int FileChunkSize = 4096;
    public const int WebSocketReceiveBufferSize = 4096;
    public const uint WintunSessionCapacity = 262144;

    public const int DhtKBucketSize = 20;
    public const int DhtRefreshPeerLimit = 50;
    public const int NodeAliveTimeoutMinutes = 15;
    public const int PeerAliveTimeoutMinutes = 5;

    public const byte MsgDht = 0x01;
    public const byte MsgPex = 0x02;
    public const byte MsgVpnData = 0x03;
    public const byte MsgChat = 0x04;
    public const byte MsgFileAnnounce = 0x05;
    public const byte MsgFileChunk = 0x06;
    public const byte MsgFileDone = 0x07;
    public const byte MsgHandshakeInit = 0x10;
    public const byte MsgHandshakeResponse = 0x11;
    public const byte MsgTyping = 0x08;
    public const byte MsgEdit = 0x09;
    public const byte MsgDelete = 0x0A;
    public const byte MsgNatPing = 0x20;
    public const byte MsgNatPong = 0x21;
    public const int HolePunchMagic = 0x50554E43;

    public const ushort StunBindingRequest = 0x0101;
    public const int StunMagicCookie = 0x2112A442;
    public const ushort StunXorMappedAddress = 0x0020;
    public const int StunMinResponseSize = 20;

    public const string HkdfSendLabel = "p2p-vpn-send";
    public const string HkdfRecvLabel = "p2p-vpn-recv";
    public const string HkdfSessionLabel = "p2p-vpn-session";

    public const string SubnetMask = "255.255.255.0";
    public const byte PrivateIpPrefix = 10;
    public const string LanDiscoveryPrefix = "P2PVPN";

    public const int MaxChatHistory = 1000;
    public const int LogRetentionDays = 30;
    public const int DefaultMaxNetworkMembers = 100;

    public const int PingPayloadSize = 28;
    public const int MinIpHeaderSize = 20;
    public const int DefaultMtu = 1420;

    public const int TrayTextMaxLength = 63;
    public const int NodeIdDisplayLength = 16;
    public const string CorsWildcard = "*";
    public const ushort ChatVersion = 0x0001;

    public const int StunReceiveTimeoutMs = 3000;
    public const int HolePunchAttempts = 10;
    public const int HolePunchDelayMs = 200;
    public const int ErrorRetryDelayMs = 5000;
    public const int LongErrorRetryDelayMs = 10000;
    public const int ConnectionMaintenanceIntervalSec = 30;
    public const int StatsBroadcastIntervalMs = 5000;
    public const int LanBroadcastIntervalMs = 3000;
    public const int BroadcastWaitTimeoutMs = 1000;
    public const int WintunWaitEventTimeoutMs = 100;
    public const int NetshProcessWaitMs = 5000;
    public const int WintunErrorRetryDelayMs = 10;
    public const int StatusUpdateIntervalMs = 5000;
}
