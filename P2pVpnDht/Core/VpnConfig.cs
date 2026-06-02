using System;
using System.Collections.Generic;

namespace P2pVpnDht.Core
{
    public class VpnConfig
    {
        public string NetworkName { get; set; } = "default";
        public int Port { get; set; } = 9876;
        public List<string> BootstrapPeers { get; set; } = new();
        public string DataDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "P2pVpnDht");
        public bool UseGui { get; set; } = true;
        public int DhtRefreshIntervalMs { get; set; } = 60000;
        public int PexIntervalMs { get; set; } = 30000;
        public int KBucketSize { get; set; } = 20;
        public int MaxPeers { get; set; } = 200;
    }
}
