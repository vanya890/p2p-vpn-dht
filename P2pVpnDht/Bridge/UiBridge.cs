using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;

namespace P2pVpnDht.Bridge;

/// <summary>
/// WebSocket bridge between .NET backend and React UI.
/// Provides JSON API for the frontend to control the VPN node.
/// </summary>
public sealed class UiBridge : IDisposable
{
    private readonly Node _node;
    private readonly ILogger _logger;
    private readonly HttpListener _httpListener;
    private readonly List<WebSocket> _clients = new();
    private readonly object _clientsLock = new();
    private readonly int _port;
    private CancellationTokenSource? _cts;

    public UiBridge(Node node, int port, ILogger logger)
    {
        _node = node;
        _logger = logger;
        _port = port;
        _httpListener = new HttpListener();
        _httpListener.Prefixes.Add($"http://127.0.0.1:{port}/");
    }

    public int Port => _port;

    public async Task StartAsync(CancellationToken ct = default)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _httpListener.Start();
        _logger.LogInformation("UI Bridge listening on ws://127.0.0.1:{Port}", Port);

        _node.OnPeerConnected += conn =>
        {
            BroadcastEvent("peer_connected", new
            {
                nodeId = Convert.ToHexString(conn.Record.NodeId)[..16],
                virtualIp = conn.VirtualIp,
                endpoint = conn.Record.Endpoint.ToString()
            });
        };

        _node.OnPeerDisconnected += ip =>
        {
            BroadcastEvent("peer_disconnected", new { virtualIp = ip });
        };

        _ = Task.Run(async () =>
        {
            while (_cts != null && !_cts.IsCancellationRequested)
            {
                try
                {
                    var context = await _httpListener.GetContextAsync();
                    if (context.Request.IsWebSocketRequest)
                    {
                        var wsContext = await context.AcceptWebSocketAsync(null);
                        _ = HandleClientAsync(wsContext.WebSocket, _cts.Token);
                    }
                    else
                    {
                        await HandleHttpAsync(context, _cts.Token);
                    }
                }
                catch (ObjectDisposedException) { break; }
                catch (HttpListenerException) { break; }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "UI Bridge accept error");
                }
            }
        }, ct);

        await Task.CompletedTask;
    }

    private async Task HandleClientAsync(WebSocket ws, CancellationToken ct)
    {
        lock (_clientsLock)
            _clients.Add(ws);

        try
        {
            var buffer = new byte[4096];
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                    break;

                if (result.MessageType == WebSocketMessageType.Text)
                {
                    var message = Encoding.UTF8.GetString(buffer, 0, result.Count);
                    var response = ProcessMessage(message);
                    if (response != null)
                    {
                        var bytes = Encoding.UTF8.GetBytes(response);
                        await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
                    }
                }
            }
        }
        catch { }
        finally
        {
            lock (_clientsLock)
                _clients.Remove(ws);
            try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
        }
    }

    private async Task HandleHttpAsync(HttpListenerContext context, CancellationToken ct)
    {
        var path = context.Request.Url?.AbsolutePath ?? "/";

        object responseObj = path switch
        {
            "/api/status" => GetStatus(),
            "/api/peers" => GetPeers(),
            "/api/config" => GetConfig(),
            "/api/dht" => GetDhtInfo(),
            _ => new { error = "not found" }
        };

        var json = JsonSerializer.Serialize(responseObj, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var bytes = Encoding.UTF8.GetBytes(json);
        context.Response.ContentType = "application/json";
        context.Response.Headers.Add("Access-Control-Allow-Origin", "*");
        await context.Response.OutputStream.WriteAsync(bytes, ct);
        context.Response.Close();
    }

    private string? ProcessMessage(string message)
    {
        try
        {
            var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            var action = root.GetProperty("action").GetString() ?? "";

            return action switch
            {
                "get_status" => JsonSerializer.Serialize(GetStatus()),
                "get_peers" => JsonSerializer.Serialize(GetPeers()),
                "get_config" => JsonSerializer.Serialize(GetConfig()),
                "get_dht" => JsonSerializer.Serialize(GetDhtInfo()),
                "connect" => HandleConnect(root),
                "ping" => HandlePing(root),
                "chat" => HandleChat(root),
                "share" => HandleShare(root),
                _ => JsonSerializer.Serialize(new { error = $"unknown action: {action}" })
            };
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { error = ex.Message });
        }
    }

    private string HandleConnect(JsonElement root)
    {
        var address = root.GetProperty("address").GetString() ?? "";
        _ = Task.Run(async () =>
        {
            try
            {
                var parts = address.Split(':');
                if (parts.Length == 2 && int.TryParse(parts[1], out var port))
                {
                    var ep = new IPEndPoint(IPAddress.Parse(parts[0]), port);
                    await _node.Dht.BootstrapAsync(ep, CancellationToken.None);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Connect error");
            }
        });
        return JsonSerializer.Serialize(new { ok = true, message = $"Connecting to {address}" });
    }

    private string HandlePing(JsonElement root)
    {
        var ip = root.GetProperty("ip").GetString() ?? "";
        _ = _node.SendDataAsync(ip, new byte[28]);
        return JsonSerializer.Serialize(new { ok = true });
    }

    private string HandleChat(JsonElement root)
    {
        var text = root.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(text))
            return JsonSerializer.Serialize(new { error = "no text" });

        _ = Task.Run(async () =>
        {
            try { await _node.Chat!.SendAsync(text); }
            catch (Exception ex) { _logger.LogError(ex, "Chat send error"); }
        });
        return JsonSerializer.Serialize(new { ok = true, text });
    }

    private string HandleShare(JsonElement root)
    {
        var path = root.TryGetProperty("path", out var p) ? p.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(path))
            return JsonSerializer.Serialize(new { error = "no path" });

        _ = Task.Run(async () =>
        {
            try { await _node.FileShare!.ShareFileAsync(path); }
            catch (Exception ex) { _logger.LogError(ex, "Share error"); }
        });
        return JsonSerializer.Serialize(new { ok = true, path });
    }

    private object GetStatus() => new
    {
        nodeId = _node.NodeIdHex,
        virtualIp = _node.VirtualIp,
        network = _node.Config.NetworkName,
        peerCount = _node.PeerCount,
        dhtCount = _node.Dht.PeerCount,
        udpPort = _node.Config.UdpPort
    };

    private object GetPeers() => _node.Connections.Select(kv => new
    {
        nodeId = kv.Key[..16],
        virtualIp = kv.Value.VirtualIp,
        endpoint = kv.Value.Record.Endpoint.ToString(),
        isAlive = kv.Value.IsAlive,
        connectedAt = kv.Value.ConnectedAt
    }).ToList();

    private object GetConfig() => new
    {
        _node.Config.NetworkName,
        _node.Config.UdpPort,
        _node.Config.Mtu,
        _node.Config.DebugLogging,
        bootstrapPeers = _node.Config.BootstrapPeers.ToList()
    };

    private object GetDhtInfo() => new
    {
        totalPeers = _node.Dht.PeerCount,
        peers = _node.Dht.GetKnownPeers().Select(p => new
        {
            nodeId = Convert.ToHexString(p.NodeId)[..16],
            endpoint = p.Endpoint.ToString(),
            isAlive = p.IsAlive,
            lastSeen = p.LastSeen
        }).ToList()
    };

    private void BroadcastEvent(string eventType, object data)
    {
        var json = JsonSerializer.Serialize(new
        {
            @event = eventType,
            data,
            timestamp = DateTime.UtcNow
        }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        var bytes = Encoding.UTF8.GetBytes(json);

        lock (_clientsLock)
        {
            foreach (var ws in _clients.ToArray())
            {
                if (ws.State != WebSocketState.Open) continue;
                try
                {
                    var sendTask = ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
                    sendTask.Wait(1000);
                }
                catch { }
            }
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _httpListener.Stop();
        _httpListener.Close();

        lock (_clientsLock)
        {
            foreach (var ws in _clients)
            {
                try { ws.Dispose(); } catch { }
            }
            _clients.Clear();
        }
    }
}
