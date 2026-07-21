using System.Net;
<<<<<<< HEAD
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;
using TunnelForge.WinTun;
using TunnelForge.WinTun.Structs;
=======
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
>>>>>>> ddedbf7c35d313d55f73d591a0c40fcb77a8f4a2

namespace P2pVpnDht.Tun;

/// <summary>
<<<<<<< HEAD
/// Wintun TUN adapter using TunnelForge.WinTun managed wrapper.
/// Creates a virtual network interface for routing IP packets.
=======
/// Wintun виртуальный сетевой адаптер.
/// Создаёт TUN-интерфейс для маршрутизации IP-пакетов через P2P сеть.
>>>>>>> ddedbf7c35d313d55f73d591a0c40fcb77a8f4a2
/// </summary>
public sealed class WintunAdapter : IDisposable
{
    private readonly string _adapterName;
    private readonly string _ipAddress;
    private readonly string _subnetMask;
    private readonly int _mtu;
    private readonly ILogger _logger;

<<<<<<< HEAD
    private IntPtr _adapterHandle = IntPtr.Zero;
    private IntPtr _sessionHandle = IntPtr.Zero;
    private IntPtr _readWaitEvent = IntPtr.Zero;
    private bool _disposed;
    private CancellationTokenSource? _cts;
    private Task? _receiveLoop;

    public Func<byte[], ValueTask>? OnPacketReceived { get; set; }
=======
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
>>>>>>> ddedbf7c35d313d55f73d591a0c40fcb77a8f4a2

    public WintunAdapter(string adapterName, string ipAddress, string subnetMask, int mtu, ILogger logger)
    {
        _adapterName = adapterName;
        _ipAddress = ipAddress;
        _subnetMask = subnetMask;
        _mtu = mtu;
        _logger = logger;
<<<<<<< HEAD

        WinTunNative.WintunSetLogger((level, timestamp, message) =>
        {
            var logLevel = level switch
            {
                WINTUN_LOGGER_LEVEL.WINTUN_LOG_WARN => LogLevel.Warning,
                WINTUN_LOGGER_LEVEL.WINTUN_LOG_ERR => LogLevel.Error,
                _ => LogLevel.Debug
            };
            _logger.Log(logLevel, "Wintun: {Message}", message);
        });
    }

    public Task StartAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Opening/creating Wintun adapter: {Name}", _adapterName);

        // Try to open existing adapter first to avoid creating duplicates
        _adapterHandle = WinTunNative.WintunOpenAdapter(_adapterName);
        if (_adapterHandle != IntPtr.Zero)
        {
            _logger.LogInformation("Reusing existing Wintun adapter: {Name}", _adapterName);
        }
        else
        {
            // No existing adapter found - create new one
            _adapterHandle = WinTunNative.WintunCreateAdapter(_adapterName, "P2P VPN", IntPtr.Zero);
            if (_adapterHandle == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                _logger.LogWarning("WintunCreateAdapter failed (error {Error}). Running in TUN-less mode.", error);
                return Task.CompletedTask;
            }
            _logger.LogInformation("Created new Wintun adapter: {Name}", _adapterName);
        }

        ConfigureAdapterIp(_adapterName, _ipAddress, _subnetMask);

        uint sessionCapacity = Constants.WintunSessionCapacity;
        _sessionHandle = WinTunNative.WintunStartSession(_adapterHandle, sessionCapacity);
        if (_sessionHandle == IntPtr.Zero)
        {
            _logger.LogError("Failed to start Wintun session");
            WinTunNative.WintunCloseAdapter(_adapterHandle);
            _adapterHandle = IntPtr.Zero;
            return Task.CompletedTask;
        }

        _readWaitEvent = WinTunNative.WintunGetReadWaitEvent(_sessionHandle);

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _receiveLoop = Task.Run(() => ReceiveLoopAsync(_cts.Token), ct);

        _logger.LogInformation("Wintun adapter started: {Ip}/{Mask}", _ipAddress, _subnetMask);
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        if (_cts != null)
        {
            await _cts.CancelAsync();
            if (_receiveLoop != null)
            {
                try { await _receiveLoop; } catch (Exception ex) {
                    _logger.LogError(ex, "Wintun receive loop error");
                }
            }
            _cts.Dispose();
        }

        if (_sessionHandle != IntPtr.Zero)
        {
            WinTunNative.WintunEndSession(_sessionHandle);
            _sessionHandle = IntPtr.Zero;
        }

        if (_adapterHandle != IntPtr.Zero)
        {
            WinTunNative.WintunCloseAdapter(_adapterHandle);
            _adapterHandle = IntPtr.Zero;
        }

        // Cleanup orphaned adapters with numbered suffixes (e.g. "P2PVPN-demo 1")
        CleanupOrphanedAdapters();

        _logger.LogInformation("Wintun adapter stopped (adapter preserved for reuse)");
    }

    private void CleanupOrphanedAdapters()
    {
        try
        {
            // Check for numbered variants and clean them up
            for (int i = 1; i <= 10; i++)
            {
                var orphanName = $"{_adapterName} {i}";
                var orphanHandle = WinTunNative.WintunOpenAdapter(orphanName);
                if (orphanHandle != IntPtr.Zero)
                {
                    WinTunNative.WintunCloseAdapter(orphanHandle);
                    _logger.LogDebug("Found orphaned adapter: {Name}", orphanName);
                }
            }
        }
        catch { }
    }

    public async Task WritePacketAsync(byte[] packet, CancellationToken ct = default)
    {
        if (_sessionHandle == IntPtr.Zero) return;

        await Task.Run(() =>
        {
            var ptr = WinTunNative.WintunAllocateSendPacket(_sessionHandle, (uint)packet.Length);
            if (ptr != IntPtr.Zero)
            {
                Marshal.Copy(packet, 0, ptr, packet.Length);
                WinTunNative.WintunSendPacket(_sessionHandle, ptr);
            }
        }, ct);
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[_mtu + 64];

        while (!ct.IsCancellationRequested && _sessionHandle != IntPtr.Zero)
        {
            try
            {
                // Wait for read event (efficient, no CPU spin)
                if (_readWaitEvent != IntPtr.Zero)
                {
                    await Task.Run(() =>
                    {
                        var waitResult = WaitForSingleObject(_readWaitEvent, Constants.WintunWaitEventTimeoutMs);
                        return waitResult;
                    }, ct);
                }

                // Drain all available packets
                while (!ct.IsCancellationRequested && _sessionHandle != IntPtr.Zero)
                {
                    int len = 0;
                    await Task.Run(() => len = ReadPacket(buffer), ct);

                    if (len > 0 && OnPacketReceived != null)
                    {
                        var packet = new byte[len];
                        Array.Copy(buffer, packet, len);
                        await OnPacketReceived(packet);
                    }
                    else
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in TUN receive loop");
                await Task.Delay(Constants.WintunErrorRetryDelayMs, ct);
            }
        }
    }

    private int ReadPacket(byte[] buffer)
    {
        if (_sessionHandle == IntPtr.Zero) return 0;

        var ptr = WinTunNative.WintunReceivePacket(_sessionHandle, out uint packetSize);
        if (ptr == IntPtr.Zero || packetSize == 0) return 0;

        var len = (int)packetSize;
        if (len > buffer.Length) len = buffer.Length;
        Marshal.Copy(ptr, buffer, 0, len);
        WinTunNative.WintunReleaseReceivePacket(_sessionHandle, ptr);
        return len;
    }

    private void ConfigureAdapterIp(string adapterName, string ip, string mask)
    {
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
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "netsh",
<<<<<<< HEAD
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
<<<<<<< HEAD
        StopAsync().GetAwaiter().GetResult();
    }
}

/// <summary>
/// Fallback TUN adapter for testing or when wintun is not available.
/// Uses a loopback socket pair to simulate TUN for local testing.
/// </summary>
public sealed class FallbackTunAdapter : IDisposable
{
    private readonly string _ipAddress;
    private readonly ILogger _logger;
    private readonly System.Collections.Concurrent.ConcurrentQueue<byte[]> _incomingQueue = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<byte[]> _outgoingQueue = new();

    public Func<byte[], ValueTask>? OnPacketReceived { get; set; }

    public FallbackTunAdapter(string ipAddress, ILogger logger)
    {
        _ipAddress = ipAddress;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Fallback TUN adapter started (no wintun.dll): {Ip}", _ipAddress);
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        _logger.LogInformation("Fallback TUN adapter stopped");
        return Task.CompletedTask;
    }

    public Task WritePacketAsync(byte[] packet, CancellationToken ct = default)
    {
        _outgoingQueue.Enqueue(packet);
        return Task.CompletedTask;
    }

    public void EnqueueIncomingPacket(byte[] packet)
    {
        _incomingQueue.Enqueue(packet);
    }

    public bool TryDequeueOutgoing(out byte[]? packet)
    {
        return _outgoingQueue.TryDequeue(out packet);
    }

    public void Dispose() { }
}
=======
        StopAsync().Wait();
    }
}
>>>>>>> ddedbf7c35d313d55f73d591a0c40fcb77a8f4a2
