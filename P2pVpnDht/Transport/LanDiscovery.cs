using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;

namespace P2pVpnDht.Transport;

/// <summary>
/// LAN peer discovery via UDP broadcast. Finds peers on the same local network
/// without any bootstrap servers, like how many P2P apps work (e.g. LAN multiplayer).
/// </summary>
public sealed class LanDiscovery : IDisposable
{
    private readonly ILogger _logger;
    private readonly UdpClient _udp;
    private readonly int _listenPort;
    private bool _disposed;
    private CancellationTokenSource? _cts;

    public event Action<IPEndPoint, string, string>? OnPeerFound;

    public LanDiscovery(int listenPort, ILogger logger)
    {
        _listenPort = listenPort;
        _logger = logger;
        _udp = new UdpClient();
        _udp.EnableBroadcast = true;
        _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _udp.Client.Bind(new IPEndPoint(IPAddress.Any, Constants.DefaultLanBroadcastPort));
    }

    public void Start(CancellationToken ct)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _ = Task.Run(() => ReceiveLoopAsync(_cts.Token), _cts.Token);
        _ = Task.Run(() => BroadcastLoopAsync(_cts.Token), _cts.Token);
        _logger.LogInformation("LAN discovery started on port {Port}", Constants.DefaultLanBroadcastPort);
    }

    private async Task BroadcastLoopAsync(CancellationToken ct)
    {
        var identity = $"{Constants.LanDiscoveryPrefix}:{_listenPort}";

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var data = Encoding.UTF8.GetBytes(identity);
                await _udp.SendAsync(data, data.Length, "255.255.255.255", Constants.DefaultLanBroadcastPort);
                await Task.Delay(Constants.LanBroadcastIntervalMs, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "LAN broadcast error");
                try { await Task.Delay(Constants.ErrorRetryDelayMs, ct); } catch (OperationCanceledException) { break; } catch (Exception ex2) { _logger.LogWarning(ex2, "Failed to wait before retrying LAN broadcast"); break; }
            }
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var result = await _udp.ReceiveAsync(ct);
                var msg = Encoding.UTF8.GetString(result.Buffer);

                if (msg.StartsWith($"{Constants.LanDiscoveryPrefix}:") && int.TryParse(msg[(Constants.LanDiscoveryPrefix.Length + 1)..], out int port))
                {
                    if (port != _listenPort)
                    {
                        var ep = new IPEndPoint(result.RemoteEndPoint.Address, port);
                        _logger.LogInformation("LAN peer found: {Endpoint}", ep);
                        OnPeerFound?.Invoke(ep, "", "");
                    }
                }
            }
            catch (OperationCanceledException) { break; }
<<<<<<< HEAD
            catch (Exception ex) {
                _logger.LogError(ex, "LAN discovery error");
=======
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error receiving LAN discovery message");
>>>>>>> buttery-gas-origin/buttery-gas
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts?.Cancel();
        _udp.Dispose();
    }
}
