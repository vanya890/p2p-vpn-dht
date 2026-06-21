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
                try { await Task.Delay(5000, _cts.Token); BroadcastStats(); }
                catch (OperationCanceledException) { break; }
                catch { }
            }
        }, ct);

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

        // API endpoints
        if (path.StartsWith("/api/"))
        {
            object responseObj = path switch
            {
                "/api/status" => GetStatus(),
                "/api/peers" => GetPeers(),
                "/api/config" => GetConfig(),
                "/api/dht" => GetDhtInfo(),
                "/api/stats" => GetStats(),
                "/api/networks" => GetKnownNetworks(),
                _ => new { error = "not found" }
            };

            var json = JsonSerializer.Serialize(responseObj, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            var bytes = Encoding.UTF8.GetBytes(json);
            context.Response.ContentType = "application/json";
            context.Response.Headers.Add("Access-Control-Allow-Origin", "*");
            await context.Response.OutputStream.WriteAsync(bytes, ct);
            context.Response.Close();
            return;
        }

        // Serve static files from wwwroot (copied from ui/dist during build)
        var distDir = Path.Combine(AppContext.BaseDirectory, "wwwroot");

        var filePath = path == "/" ? "index.html" : path.TrimStart('/');
        var fullPath = Path.Combine(distDir, filePath);

        if (File.Exists(fullPath))
        {
            var ext = Path.GetExtension(fullPath).ToLower();
            var contentType = ext switch
            {
                ".html" => "text/html",
                ".js" => "application/javascript",
                ".css" => "text/css",
                ".json" => "application/json",
                ".png" => "image/png",
                ".ico" => "image/x-icon",
                _ => "application/octet-stream"
            };

            var fileBytes = await File.ReadAllBytesAsync(fullPath, ct);
            context.Response.ContentType = contentType;
            context.Response.ContentLength64 = fileBytes.Length;
            context.Response.Headers.Add("Access-Control-Allow-Origin", "*");
            await context.Response.OutputStream.WriteAsync(fileBytes, ct);
            context.Response.Close();
        }
        else
        {
            // SPA fallback: serve index.html for any non-file route
            var indexPath = Path.Combine(distDir, "index.html");
            if (File.Exists(indexPath))
            {
                var indexBytes = await File.ReadAllBytesAsync(indexPath, ct);
                context.Response.ContentType = "text/html";
                context.Response.ContentLength64 = indexBytes.Length;
                await context.Response.OutputStream.WriteAsync(indexBytes, ct);
            }
            else
            {
                var msg = Encoding.UTF8.GetBytes("UI not built. Run: cd ui && npx vite build");
                context.Response.ContentType = "text/plain";
                context.Response.StatusCode = 404;
                await context.Response.OutputStream.WriteAsync(msg, ct);
            }
            context.Response.Close();
        }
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
                "get_stats" => JsonSerializer.Serialize(GetStats()),
                "connect" => HandleConnect(root),
                "ping" => HandlePing(root),
                "chat" => HandleChat(root),
                "share" => HandleShare(root),
                "send_file" => HandleSendFile(root),
                "disconnect" => HandleDisconnect(root),
                "save_config" => HandleSaveConfig(root),
                "join_network" => HandleJoinNetwork(root),
                "create_network" => HandleCreateNetwork(root),
                "get_networks" => JsonSerializer.Serialize(GetKnownNetworks()),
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
        var filePath = root.TryGetProperty("path", out var p) ? p.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(filePath))
            return JsonSerializer.Serialize(new { error = "no path" });

        _ = Task.Run(async () =>
        {
            try { await _node.FileShare!.ShareFileAsync(filePath); }
            catch (Exception ex) { _logger.LogError(ex, "Share error"); }
        });
        return JsonSerializer.Serialize(new { ok = true, path = filePath });
    }

    private string HandleSendFile(JsonElement root)
    {
        var ip = root.TryGetProperty("ip", out var ipEl) ? ipEl.GetString() ?? "" : "";
        var path = root.TryGetProperty("path", out var pEl) ? pEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(ip) || string.IsNullOrEmpty(path))
            return JsonSerializer.Serialize(new { error = "ip and path required" });

        _ = Task.Run(async () =>
        {
            try { await _node.FileShare!.SendFileAsync(ip, path); }
            catch (Exception ex) { _logger.LogError(ex, "Send file error"); }
        });
        return JsonSerializer.Serialize(new { ok = true, ip, path });
    }

    private string HandleDisconnect(JsonElement root)
    {
        var ip = root.TryGetProperty("ip", out var ipEl) ? ipEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(ip))
            return JsonSerializer.Serialize(new { error = "ip required" });

        _ = Task.Run(async () =>
        {
            try { await _node.DisconnectPeerAsync(ip); }
            catch (Exception ex) { _logger.LogError(ex, "Disconnect error"); }
        });
        return JsonSerializer.Serialize(new { ok = true, ip });
    }

    private string HandleSaveConfig(JsonElement root)
    {
        try
        {
            PersistentConfig.Save(_node.Config);
            return JsonSerializer.Serialize(new { ok = true });
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { error = ex.Message });
        }
    }

    private string HandleJoinNetwork(JsonElement root)
    {
        var name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(name))
            return JsonSerializer.Serialize(new { error = "name required" });

        _ = Task.Run(async () =>
        {
            try
            {
                _node.NetworkStore.Add(name);
                await _node.JoinNetworkAsync(name);
            }
            catch (Exception ex) { _logger.LogError(ex, "Join network error"); }
        });
        return JsonSerializer.Serialize(new { ok = true, name });
    }

    private string HandleCreateNetwork(JsonElement root)
    {
        var name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(name))
            return JsonSerializer.Serialize(new { error = "name required" });

        _ = Task.Run(async () =>
        {
            try
            {
                _logger.LogInformation("Creating network: {Network}", name);
                _node.NetworkStore.Add(name);
                var targetId = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name));
                await _node.Dht.FindNodeAsync(targetId, CancellationToken.None);
            }
            catch (Exception ex) { _logger.LogError(ex, "Create network error"); }
        });
        return JsonSerializer.Serialize(new { ok = true, name, virtualIp = _node.VirtualIp });
    }

    private object GetKnownNetworks() => new
    {
        networks = _node.NetworkStore.Networks.ToList()
    };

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

    private object GetStats() => new
    {
        bytesSent = _node.BytesSent,
        bytesReceived = _node.BytesReceived,
        packetsSent = _node.PacketsSent,
        packetsReceived = _node.PacketsReceived,
        handshakeCount = _node.HandshakeCount,
        uptime = (long)_node.Uptime.TotalSeconds,
        externalEndpoint = _node.ExternalEndpoint?.ToString()
    };

    private void BroadcastStats()
    {
        BroadcastEvent("stats_update", GetStats());
    }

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
