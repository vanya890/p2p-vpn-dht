using System.Buffers;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace P2pVpnDht.Transport;

/// <summary>
/// UDP transport: one socket for all message types.
/// </summary>
public sealed class UdpTransport : IDisposable
{
    private readonly UdpClient _udp;
    private readonly ILogger _logger;
    private readonly ArrayPool<byte> _pool = ArrayPool<byte>.Shared;
    private Task? _receiveTask;
    private bool _disposed;

    public int LocalPort => ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;

    private const int OptimalBufferSize = 125_000;

    public IPEndPoint? LocalEndpoint => (IPEndPoint?)_udp.Client.LocalEndPoint;

    public UdpTransport(int port, ILogger logger)
    {
        _udp = new UdpClient(port);
        _udp.Client.ReceiveBufferSize = OptimalBufferSize;
        _udp.Client.SendBufferSize = OptimalBufferSize;
        _logger = logger;
    }

    public void StartReceive(Func<IPEndPoint, byte[], ValueTask> onMessage, CancellationToken ct)
    {
        _receiveTask = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var result = await _udp.ReceiveAsync(ct);
                    var data = _pool.Rent(result.Buffer.Length);
                    try
                    {
                        Buffer.BlockCopy(result.Buffer, 0, data, 0, result.Buffer.Length);
                        await onMessage(result.RemoteEndPoint, data);
                    }
                    finally
                    {
                        _pool.Return(data);
                    }
                }
                catch (ObjectDisposedException) { break; }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "UDP receive error");
                    try { await Task.Delay(100, ct); } catch (OperationCanceledException) { break; } catch (Exception ex2) { _logger.LogWarning(ex2, "Failed to wait before retrying UDP receive"); break; }
                }
            }
        }, ct);
    }

    public async Task SendAsync(IPEndPoint endpoint, byte[] data, CancellationToken ct = default)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(UdpTransport));
        var buf = new ReadOnlyMemory<byte>(data);
        await _udp.SendAsync(buf, endpoint, ct);
    }

    public byte[] RentBuffer(int minimumSize) => _pool.Rent(minimumSize);

    public void ReturnBuffer(byte[] buffer) => _pool.Return(buffer);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _udp.Dispose();
    }
}
