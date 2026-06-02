using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace P2pVpnDht.Transport;

/// <summary>
/// UDP транспорт: один сокет для всех типов сообщений.
/// </summary>
public sealed class UdpTransport : IDisposable
{
    private readonly UdpClient _udp;
    private readonly ILogger _logger;
    private readonly IPEndPoint _localEndpoint;
    private Task? _receiveTask;
    private bool _disposed;

    public UdpTransport(int port, ILogger logger)
    {
        _localEndpoint = new IPEndPoint(IPAddress.Any, port);
        _udp = new UdpClient(port);
        _udp.Client.ReceiveBufferSize = 2 * 1024 * 1024; // 2MB
        _udp.Client.SendBufferSize = 2 * 1024 * 1024;
        _logger = logger;
    }

    /// <summary>
    /// Запускает цикл приёма сообщений.
    /// </summary>
    public void StartReceive(Func<IPEndPoint, byte[], ValueTask> onMessage, CancellationToken ct)
    {
        _receiveTask = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var result = await _udp.ReceiveAsync();
                    await onMessage(result.RemoteEndPoint, result.Buffer);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "UDP receive error");
                    await Task.Delay(100, ct);
                }
            }
        }, ct);
    }

    /// <summary>
    /// Отправляет данные на указанный endpoint.
    /// </summary>
    public async Task SendAsync(IPEndPoint endpoint, byte[] data, CancellationToken ct = default)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(UdpTransport));
        await _udp.SendAsync(data, data.Length, endpoint, ct);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _udp.Dispose();
    }
}
