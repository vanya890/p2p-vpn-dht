using System.Windows;

namespace P2pVpnDht;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        
        // Глобальная обработка исключений
        DispatcherUnhandledException += (s, args) =>
        {
            MessageBox.Show($"Ошибка: {args.Exception.Message}", "P2P VPN DHT", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
    }
}
