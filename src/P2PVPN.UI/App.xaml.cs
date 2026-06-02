using System;
using System.Windows;
using P2PVPN.Core;
using P2PVPN.DHT.Implementation;
using P2PVPN.Network.Implementation;
using P2PVPN.Encryption.Implementation;
using P2PVPN.Core.Interfaces;

namespace P2PVPN.UI
{
    public partial class App : Application
    {
        private P2PVpnController? _vpnController;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            
            InitializeVpn();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            ShutdownVpn();
            base.OnExit(e);
        }

        private void InitializeVpn()
        {
            try
            {
                var logger = new ConsoleLogger("VPN-UI");
                
                // Create components
                var dhtNode = new KademliaDhtNode(logger);
                var p2pNetwork = new P2PNetworkNode(logger, 0);
                var encryptionProvider = new CryptoProvider();

                // Create controller
                _vpnController = new P2PVpnController(dhtNode, p2pNetwork, encryptionProvider, logger);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error initializing VPN: {ex.Message}", "Initialization Error", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
            }
        }

        private async void ShutdownVpn()
        {
            if (_vpnController != null)
            {
                try
                {
                    await _vpnController.ShutdownAsync();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error shutting down VPN: {ex}");
                }
            }
        }

        public P2PVpnController? VpnController => _vpnController;
    }
}
