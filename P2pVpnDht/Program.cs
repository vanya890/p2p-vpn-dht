using System;
using System.Threading.Tasks;
using P2pVpnDht.Core;
using P2pVpnDht.UI;

namespace P2pVpnDht
{
    class Program
    {
        static async Task Main(string[] args)
        {
            try
            {
                var config = ParseCommandLine(args);
                
                if (config.UseGui)
                {
                    // Start WPF application
                    var app = new System.Windows.Application();
                    var mainWindow = new MainWindow();
                    app.Run(mainWindow);
                }
                else
                {
                    // Console mode
                    var node = new VpnNode(config);
                    await node.StartAsync();
                    
                    Console.WriteLine("P2P VPN Node started. Press Ctrl+C to stop.");
                    Console.CancelKeyPress += (s, e) =>
                    {
                        e.Cancel = true;
                        node.Stop();
                    };
                    
                    while (true)
                    {
                        await Task.Delay(1000);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
                Environment.Exit(1);
            }
        }

        static VpnConfig ParseCommandLine(string[] args)
        {
            var config = new VpnConfig
            {
                NetworkName = "default",
                Port = 9876,
                UseGui = true
            };

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i].ToLower())
                {
                    case "--network":
                        if (i + 1 < args.Length) config.NetworkName = args[++i];
                        break;
                    case "--port":
                        if (i + 1 < args.Length && int.TryParse(args[++i], out int port))
                            config.Port = port;
                        break;
                    case "--bootstrap":
                        if (i + 1 < args.Length) config.BootstrapPeers.Add(args[++i]);
                        break;
                    case "--console":
                        config.UseGui = false;
                        break;
                    case "--datadir":
                        if (i + 1 < args.Length) config.DataDirectory = args[++i];
                        break;
                }
            }

            return config;
        }
    }
}
