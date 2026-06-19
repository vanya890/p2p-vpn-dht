using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace P2pVpnDht.Tun;

/// <summary>
/// Wintun TUN adapter for Windows. P/Invoke wrapper around wintun.dll.
/// Creates a virtual network interface for routing IP packets.
/// </summary>
public sealed class WintunAdapter : IDisposable
{
    private readonly string _adapterName;
    private readonly string _ipAddress;
    private readonly string _subnetMask;
    private readonly int _mtu;
    private readonly ILogger _logger;

    private IntPtr _adapterHandle;
    private IntPtr _sessionHandle;
    private bool _disposed;
    private Task? _receiveLoop;
    private CancellationTokenSource? _cts;

    public const int DefaultMtu = 1420;

    public Func<byte[], ValueTask>? OnPacketReceived { get; set; }

    [DllImport("wintun.dll", EntryPoint = "WintunCreateAdapter", CallingConvention = CallingConvention.StdCall)]
    private static extern IntPtr WintunCreateAdapter(
        [MarshalAs(UnmanagedType.LPWStr)] string name,
        [MarshalAs(UnmanagedType.LPWStr)] string tunnelType,
        IntPtr reg);

    [DllImport("wintun.dll", EntryPoint = "WintunStartAdapter", CallingConvention = CallingConvention.StdCall)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WintunStartAdapter(IntPtr adapter);

    [DllImport("wintun.dll", EntryPoint = "WintunStopAdapter", CallingConvention = CallingConvention.StdCall)]
    private static extern void WintunStopAdapter(IntPtr adapter);

    [DllImport("wintun.dll", EntryPoint = "WintunFreeAdapter", CallingConvention = CallingConvention.StdCall)]
    private static extern void WintunFreeAdapter(IntPtr adapter);

    [DllImport("wintun.dll", EntryPoint = "WintunStartSession", CallingConvention = CallingConvention.StdCall)]
    private static extern IntPtr WintunStartSession(IntPtr adapter, uint capacity);

    [DllImport("wintun.dll", EntryPoint = "WintunEndSession", CallingConvention = CallingConvention.StdCall)]
    private static extern void WintunEndSession(IntPtr session);

    [DllImport("wintun.dll", EntryPoint = "WintunReceivePacket", CallingConvention = CallingConvention.StdCall)]
    private static extern IntPtr WintunReceivePacket(IntPtr session, out uint packetSize);

    [DllImport("wintun.dll", EntryPoint = "WintunReleaseReceivePacket", CallingConvention = CallingConvention.StdCall)]
    private static extern void WintunReleaseReceivePacket(IntPtr session, IntPtr packet);

    [DllImport("wintun.dll", EntryPoint = "WintunAllocateSendPacket", CallingConvention = CallingConvention.StdCall)]
    private static extern IntPtr WintunAllocateSendPacket(IntPtr session, uint packetSize);

    [DllImport("wintun.dll", EntryPoint = "WintunSendPacket", CallingConvention = CallingConvention.StdCall)]
    private static extern void WintunSendPacket(IntPtr session, IntPtr packet);

    [DllImport("wintun.dll", EntryPoint = "WintunGetAdapterLuid", CallingConvention = CallingConvention.StdCall)]
    private static extern void WintunGetAdapterLuid(IntPtr adapter, out long luid);

    public WintunAdapter(string adapterName, string ipAddress, string subnetMask, int mtu, ILogger logger)
    {
        _adapterName = adapterName;
        _ipAddress = ipAddress;
        _subnetMask = subnetMask;
        _mtu = mtu;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Creating Wintun adapter: {Name}", _adapterName);

        _adapterHandle = WintunCreateAdapter(_adapterName, "P2P VPN", IntPtr.Zero);
        if (_adapterHandle == IntPtr.Zero)
        {
            _logger.LogWarning("wintun.dll not found or failed. Running in TUN-less mode.");
            return Task.CompletedTask;
        }

        if (!WintunStartAdapter(_adapterHandle))
        {
            _logger.LogError("Failed to start Wintun adapter");
            WintunFreeAdapter(_adapterHandle);
            _adapterHandle = IntPtr.Zero;
            return Task.CompletedTask;
        }

        ConfigureAdapterIp(_adapterName, _ipAddress, _subnetMask);

        uint sessionCapacity = 256;
        _sessionHandle = WintunStartSession(_adapterHandle, sessionCapacity);
        if (_sessionHandle == IntPtr.Zero)
        {
            _logger.LogError("Failed to start Wintun session");
            WintunStopAdapter(_adapterHandle);
            WintunFreeAdapter(_adapterHandle);
            _adapterHandle = IntPtr.Zero;
            return Task.CompletedTask;
        }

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
                await _receiveLoop;
            _cts.Dispose();
        }

        if (_sessionHandle != IntPtr.Zero)
        {
            WintunEndSession(_sessionHandle);
            _sessionHandle = IntPtr.Zero;
        }

        if (_adapterHandle != IntPtr.Zero)
        {
            WintunStopAdapter(_adapterHandle);
            WintunFreeAdapter(_adapterHandle);
            _adapterHandle = IntPtr.Zero;
        }

        _logger.LogInformation("Wintun adapter stopped");
    }

    public async Task WritePacketAsync(byte[] packet, CancellationToken ct = default)
    {
        if (_sessionHandle == IntPtr.Zero) return;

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

    public int ReadPacket(byte[] buffer)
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

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[_mtu + 64];
        while (!ct.IsCancellationRequested && _sessionHandle != IntPtr.Zero)
        {
            try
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
                    await Task.Delay(1, ct);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in TUN receive loop");
                await Task.Delay(10, ct);
            }
        }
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
            proc?.WaitForExit(5000);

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
            proc2?.WaitForExit(5000);

            _logger.LogInformation("Adapter IP configured: {Ip}", ip);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to configure adapter IP via netsh");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopAsync().GetAwaiter().GetResult();
    }
}

/// <summary>
/// Fallback TUN adapter that works without wintun.dll.
/// Used for testing or when wintun is not available.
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

    public void Dispose()
    {
        // No resources to dispose in fallback mode
    }
}
