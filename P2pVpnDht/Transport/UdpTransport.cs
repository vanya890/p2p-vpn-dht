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
    private byte[]? _recvBuf;
    private bool _disposed;

    public int LocalPort => ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;

    public UdpTransport(int port, ILogger logger)
    {
        _udp = new UdpClient(port);
        _udp.Client.ReceiveBufferSize = 2 * 1024 * 1024;
        _udp.Client.SendBufferSize = 2 * 1024 * 1024;
        _logger = logger;
    }

    public void StartReceive(Func<IPEndPoint, byte[], ValueTask> onMessage, CancellationToken ct)
    {
        _recvBuf = _pool.Rent(65536);

        _receiveTask = Task.Run(async () =>
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        var result = await _udp.ReceiveAsync(ct);
                        var data = new byte[result.Buffer.Length];
                        Buffer.BlockCopy(result.Buffer, 0, data, 0, result.Buffer.Length);
                        await onMessage(result.RemoteEndPoint, data);
                    }
                    catch (ObjectDisposedException) { break; }
                    catch (OperationCanceledException) { break; }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "UDP receive error");
                        try { await Task.Delay(100, ct); } catch { break; }
                    }
                }
            }
            finally
            {
                if (_recvBuf != null)
                {
                    _pool.Return(_recvBuf);
                    _recvBuf = null;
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
        if (_recvBuf != null)
        {
            _pool.Return(_recvBuf);
            _recvBuf = null;
        }
        _udp.Dispose();
    }
}
