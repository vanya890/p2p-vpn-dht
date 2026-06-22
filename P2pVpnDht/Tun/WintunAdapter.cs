using System.Net;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;
using TunnelForge.WinTun;
using TunnelForge.WinTun.Structs;

namespace P2pVpnDht.Tun;

/// <summary>
/// Wintun TUN adapter using TunnelForge.WinTun managed wrapper.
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
    private IntPtr _readWaitEvent = IntPtr.Zero;
    private bool _disposed;
    private CancellationTokenSource? _cts;
    private Task? _receiveLoop;

    public Func<byte[], ValueTask>? OnPacketReceived { get; set; }

    public WintunAdapter(string adapterName, string ipAddress, string subnetMask, int mtu, ILogger logger)
    {
        _adapterName = adapterName;
        _ipAddress = ipAddress;
        _subnetMask = subnetMask;
        _mtu = mtu;
        _logger = logger;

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
                try { await _receiveLoop; } catch { }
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

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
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
