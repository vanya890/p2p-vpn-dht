using System.Net;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;

namespace P2pVpnDht.Tun;

/// <summary>
/// Wintun TUN adapter using P/Invoke to call Wintun native API.
/// Creates a virtual network interface for routing IP packets.
/// </summary>
public sealed class WintunAdapter : IDisposable
{
    private readonly string _adapterName;
    private readonly string _ipAddress;
    private readonly string _subnetMask;
    private readonly int _mtu;
    private readonly ILogger _logger;

    private IntPtr _adapterHandle = IntPtr.Zero;
    private IntPtr _sessionHandle = IntPtr.Zero;
    private bool _disposed;
    private CancellationTokenSource? _cts;
    private Task? _receiveLoop;

    private const string WintunDllName = "wintun.dll";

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
    private static extern IntPtr WintunReceivePacket(IntPtr session, out uint packetSize);

    [DllImport(WintunDllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void WintunReleaseReceivePacket(IntPtr session, IntPtr packet);

    [DllImport(WintunDllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr WintunAllocateSendPacket(IntPtr session, uint packetSize);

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

    public async Task StartAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Opening/creating Wintun adapter: {Name}", _adapterName);

        try
        {
            _adapterHandle = WintunOpenAdapter(_adapterName);
            if (_adapterHandle != IntPtr.Zero)
            {
                _logger.LogInformation("Reusing existing Wintun adapter: {Name}", _adapterName);
            }
            else
            {
                _adapterHandle = WintunCreateAdapter(_adapterName, "P2P VPN", IntPtr.Zero);
                if (_adapterHandle == IntPtr.Zero)
                {
                    var error = Marshal.GetLastWin32Error();
                    _logger.LogWarning(ex: null, "WintunCreateAdapter failed with error {Error}. Running in TUN-less mode.", error);
                    return;
                }
                _logger.LogInformation("Created new Wintun adapter: {Name}", _adapterName);
            }

            ConfigureAdapterIp(_adapterName, _ipAddress, _subnetMask);

            uint sessionCapacity = Constants.WintunSessionCapacity;
            _sessionHandle = WintunStartSession(_adapterHandle, sessionCapacity);
            if (_sessionHandle == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                _logger.LogError(ex: null, "Failed to start Wintun session (error {Error})", error);
                WintunCloseAdapter(_adapterHandle);
                _adapterHandle = IntPtr.Zero;
                return;
            }

            _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _receiveLoop = Task.Run(() => ReceiveLoopAsync(_cts.Token), ct);

            _logger.LogInformation("Wintun adapter started: {Ip}/{Mask}", _ipAddress, _subnetMask);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start Wintun adapter");
            await StopAsync();
            throw;
        }
    }

    public async Task StopAsync()
    {
        _logger.LogInformation("Stopping Wintun adapter");

        if (_cts != null)
        {
            await _cts.CancelAsync();
            if (_receiveLoop != null)
            {
<<<<<<< HEAD
                try { await _receiveLoop; } catch (Exception ex) {
                    _logger.LogError(ex, "Wintun receive loop error");
=======
                try
                {
                    await _receiveLoop;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Error waiting for receive loop to complete");
>>>>>>> buttery-gas-origin/buttery-gas
                }
            }
            _cts.Dispose();
            _cts = null;
        }

        if (_sessionHandle != IntPtr.Zero)
        {
            WintunEndSession(_sessionHandle);
            _sessionHandle = IntPtr.Zero;
        }

        if (_adapterHandle != IntPtr.Zero)
        {
            WintunCloseAdapter(_adapterHandle);
            _adapterHandle = IntPtr.Zero;
        }

        CleanupOrphanedAdapters();

        _logger.LogInformation("Wintun adapter stopped");
    }

    private void CleanupOrphanedAdapters()
    {
        try
        {
            for (int i = 1; i <= 10; i++)
            {
                var orphanName = $"{_adapterName} {i}";
                var orphanHandle = WintunOpenAdapter(orphanName);
                if (orphanHandle != IntPtr.Zero)
                {
                    WintunCloseAdapter(orphanHandle);
                    _logger.LogDebug("Found and closed orphaned adapter: {Name}", orphanName);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error cleaning up orphaned adapters");
        }
    }

    public async Task WritePacketAsync(byte[] packet, CancellationToken ct = default)
    {
        if (_sessionHandle == IntPtr.Zero) return;

        try
        {
            await Task.Run(() =>
            {
                var ptr = WintunAllocateSendPacket(_sessionHandle, (uint)packet.Length);
                if (ptr != IntPtr.Zero)
                {
                    Marshal.Copy(packet, 0, ptr, packet.Length);
                    WintunSendPacket(_sessionHandle, ptr);
                }
            }, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to write packet to Wintun adapter");
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[_mtu + 64];

        while (!ct.IsCancellationRequested && _sessionHandle != IntPtr.Zero)
        {
            try
            {
                while (!ct.IsCancellationRequested && _sessionHandle != IntPtr.Zero)
                {
                    int len = ReadPacket(buffer);
                    if (len > 0)
                    {
                        var packet = new byte[len];
                        Array.Copy(buffer, packet, len);
                        OnPacketReceived?.Invoke(packet);
                    }
                    else
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in Wintun receive loop");
                await Task.Delay(Constants.WintunErrorRetryDelayMs, ct);
            }
        }
    }

    private int ReadPacket(byte[] buffer)
    {
        if (_sessionHandle == IntPtr.Zero) return 0;

        var ptr = WintunReceivePacket(_sessionHandle, out uint packetSize);
        if (ptr == IntPtr.Zero || packetSize == 0) return 0;

        var len = (int)packetSize;
        if (len > buffer.Length) len = buffer.Length;
        Marshal.Copy(ptr, buffer, 0, len);
        WintunReleaseReceivePacket(_sessionHandle, ptr);
        return len;
    }

    private void ConfigureAdapterIp(string adapterName, string ip, string mask)
    {
<<<<<<< HEAD
=======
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
            try { await _readTask; } catch (Exception ex) {
                _logger.LogError(ex, "Wintun read task error");
            }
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
>>>>>>> ddedbf7c35d313d55f73d591a0c40fcb77a8f4a2
=======
>>>>>>> buttery-gas-origin/buttery-gas
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = $"interface ip set address name=\"{adapterName}\" source=static addr={ip} mask={mask} gateway=none",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = System.Diagnostics.Process.Start(psi);
            proc?.WaitForExit(Constants.NetshProcessWaitMs);

            var psi2 = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = $"interface ip set dns name=\"{adapterName}\" source=static addr=none",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc2 = System.Diagnostics.Process.Start(psi2);
            proc2?.WaitForExit(Constants.NetshProcessWaitMs);

            _logger.LogInformation("Adapter IP configured: {Ip}", ip);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to configure adapter IP via netsh");
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);
=======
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
>>>>>>> ddedbf7c35d313d55f73d591a0c40fcb77a8f4a2

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopAsync().GetAwaiter().GetResult();
    }
}
