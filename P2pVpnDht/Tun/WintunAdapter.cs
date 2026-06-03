using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace P2pVpnDht.Tun;

/// <summary>
/// Wintun виртуальный сетевой адаптер.
/// Создаёт TUN-интерфейс для маршрутизации IP-пакетов через P2P сеть.
/// </summary>
public sealed class WintunAdapter : IDisposable
{
    private readonly string _adapterName;
    private readonly string _ipAddress;
    private readonly string _subnetMask;
    private readonly int _mtu;
    private readonly ILogger _logger;

    private IntPtr _session;
    private IntPtr _adapter;
    private bool _disposed;
    private CancellationTokenSource? _readCts;
    private Task? _readTask;

    // Wintun DLL path
    private const string WintunDllName = "wintun.dll";

    // Wintun native functions
    [DllImport(WintunDllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr WintunCreateAdapter(string name, string tunnelType, IntPtr guid);

    [DllImport(WintunDllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr WintunOpenAdapter(string name);

    [DllImport(WintunDllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void WintunCloseAdapter(IntPtr adapter);

    [DllImport(WintunDllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr WintunStartSession(IntPtr adapter, int capacity);

    [DllImport(WintunDllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void WintunEndSession(IntPtr session);

    [DllImport(WintunDllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr WintunReceivePacket(IntPtr session, out int packetSize);

    [DllImport(WintunDllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void WintunReleaseReceivePacket(IntPtr session, IntPtr packet);

    [DllImport(WintunDllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr WintunAllocateSendPacket(IntPtr session, int packetSize);

    [DllImport(WintunDllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void WintunSendPacket(IntPtr session, IntPtr packet);

    [DllImport(WintunDllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void WintunSetLogger(IntPtr logger);

    public WintunAdapter(string adapterName, string ipAddress, string subnetMask, int mtu, ILogger logger)
    {
        _adapterName = adapterName;
        _ipAddress = ipAddress;
        _subnetMask = subnetMask;
        _mtu = mtu;
        _logger = logger;
    }

    /// <summary>
    /// Запускает Wintun адаптер.
    /// </summary>
    public async Task StartAsync(CancellationToken ct)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(WintunAdapter));

        _logger.LogInformation("Starting Wintun adapter: {Name} ({Ip}/{Mask}, MTU={Mtu})",
            _adapterName, _ipAddress, _subnetMask, _mtu);

        // Проверяем наличие wintun.dll
        var dllPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, WintunDllName);
        if (!File.Exists(dllPath))
        {
            _logger.LogWarning("wintun.dll not found at {Path}. Download from https://wintun.net", dllPath);
            // В production: скачать автоматически
        }

        try
        {
            // Создаём или открываем адаптер
            _adapter = WintunCreateAdapter(_adapterName, "P2PVPN", IntPtr.Zero);
            if (_adapter == IntPtr.Zero)
            {
                // Пробуем открыть существующий
                _adapter = WintunOpenAdapter(_adapterName);
                if (_adapter == IntPtr.Zero)
                {
                    throw new InvalidOperationException("Failed to create/open Wintun adapter");
                }
            }

            // Запускаем сессию
            _session = WintunStartSession(_adapter, 0x400000); // 4MB ring buffer
            if (_session == IntPtr.Zero)
            {
                throw new InvalidOperationException("Failed to start Wintun session");
            }

            // Настраиваем IP адрес
            ConfigureIpAddress();

            // Запускаем чтение пакетов
            _readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _readTask = Task.Run(() => ReadLoopAsync(_readCts.Token), ct);

            _logger.LogInformation("Wintun adapter started successfully");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start Wintun adapter");
            throw;
        }
    }

    /// <summary>
    /// Читает следующий IP-пакет из адаптера.
    /// </summary>
    public async Task<int> ReadPacketAsync(byte[] buffer, CancellationToken ct)
    {
        if (_session == IntPtr.Zero) return 0;

        // WintunReceivePacket — blocking call
        // В реальном коде нужно использовать async pattern
        return await Task.Run(() =>
        {
            var packet = WintunReceivePacket(_session, out var packetSize);
            if (packet == IntPtr.Zero) return 0;

            if (packetSize <= buffer.Length)
            {
                Marshal.Copy(packet, buffer, 0, packetSize);
            }

            WintunReleaseReceivePacket(_session, packet);
            return packetSize;
        }, ct);
    }

    /// <summary>
    /// Отправляет IP-пакет через адаптер.
    /// </summary>
    public void SendPacket(ReadOnlySpan<byte> packet)
    {
        if (_session == IntPtr.Zero) return;

        var sendPtr = WintunAllocateSendPacket(_session, packet.Length);
        if (sendPtr == IntPtr.Zero) return;

        Marshal.Copy(packet.ToArray(), 0, sendPtr, packet.Length);
        WintunSendPacket(_session, sendPtr);
    }

    /// <summary>
    /// Останавливает адаптер.
    /// </summary>
    public async Task StopAsync()
    {
        _readCts?.Cancel();
        if (_readTask != null)
        {
            try { await _readTask; } catch { }
        }

        if (_session != IntPtr.Zero)
        {
            WintunEndSession(_session);
            _session = IntPtr.Zero;
        }

        if (_adapter != IntPtr.Zero)
        {
            WintunCloseAdapter(_adapter);
            _adapter = IntPtr.Zero;
        }

        _logger.LogInformation("Wintun adapter stopped");
    }

    private void ConfigureIpAddress()
    {
        // Используем netsh для настройки IP
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = $"interface ip set address name=\"{_adapterName}\" static {_ipAddress} {_subnetMask}",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                Verb = "runas" // Требует админских прав
            };

            using var process = System.Diagnostics.Process.Start(psi);
            process?.WaitForExit();

            _logger.LogInformation("IP configured: {Ip}/{Mask}", _ipAddress, _subnetMask);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to configure IP address");
            throw new InvalidOperationException(
                "Не удалось настроить IP адрес. Запустите приложение от имени администратора.", ex);
        }
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[_mtu];
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var len = await ReadPacketAsync(buffer, ct);
                if (len > 0)
                {
                    OnPacketReceived(buffer.AsSpan(0, len));
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading from Wintun");
                await Task.Delay(100, ct);
            }
        }
    }

    /// <summary>
    /// Событие получения пакета из TUN адаптера.
    /// </summary>
    public event Action<ReadOnlyMemory<byte>>? PacketReceived;

    private void OnPacketReceived(ReadOnlyMemory<byte> packet)
    {
        PacketReceived?.Invoke(packet);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopAsync().Wait();
    }
}
