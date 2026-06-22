using System.Collections.Concurrent;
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
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly ConcurrentDictionary<string, string> _staticJsonCache = new();
    private CancellationTokenSource? _cts;

    public UiBridge(Node node, int port, ILogger logger)
    {
        _node = node;
        _logger = logger;
        _port = port;
        _httpListener = new HttpListener();
        _httpListener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _jsonOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        CacheStaticResponses();
    }

    private void CacheStaticResponses()
    {
        _staticJsonCache["unknown_action"] = JsonSerializer.Serialize(new { error = "unknown action" }, _jsonOptions);
        _staticJsonCache["no_text"] = JsonSerializer.Serialize(new { error = "no text" }, _jsonOptions);
        _staticJsonCache["ip_required"] = JsonSerializer.Serialize(new { error = "ip required" }, _jsonOptions);
        _staticJsonCache["ip_path_required"] = JsonSerializer.Serialize(new { error = "ip and path required" }, _jsonOptions);
        _staticJsonCache["name_required"] = JsonSerializer.Serialize(new { error = "name required" }, _jsonOptions);
        _staticJsonCache["no_path"] = JsonSerializer.Serialize(new { error = "no path" }, _jsonOptions);
    }

    private string GetCachedOrSerialize(string key, object obj)
    {
        if (_staticJsonCache.TryGetValue(key, out var cached))
            return cached;
        return JsonSerializer.Serialize(obj, _jsonOptions);
    }

    public int Port => _port;

    public async Task StartAsync(CancellationToken ct = default)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _httpListener.Start();
        _logger.LogInformation("UI Bridge listening on ws://127.0.0.1:{Port}", Port);

        _node.OnPeerConnected += conn =>
        {
            _ = BroadcastEventAsync("peer_connected", new
            {
                nodeId = Convert.ToHexString(conn.Record.NodeId)[..Constants.NodeIdDisplayLength],
                virtualIp = conn.VirtualIp,
                endpoint = conn.Record.Endpoint.ToString()
            });
        };

        _node.OnPeerDisconnected += ip =>
        {
            _ = BroadcastEventAsync("peer_disconnected", new { virtualIp = ip });
        };

        _ = Task.Run(async () =>
        {
            while (_cts != null && !_cts.IsCancellationRequested)
            {
                try { await Task.Delay(Constants.StatsBroadcastIntervalMs, _cts.Token); BroadcastStats(); }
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
            var buffer = new byte[Constants.WebSocketReceiveBufferSize];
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
            context.Response.Headers.Add("Access-Control-Allow-Origin", Constants.CorsWildcard);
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
            context.Response.Headers.Add("Access-Control-Allow-Origin", Constants.CorsWildcard);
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
                "get_status" => JsonSerializer.Serialize(GetStatus(), _jsonOptions),
                "get_peers" => JsonSerializer.Serialize(GetPeers(), _jsonOptions),
                "get_config" => JsonSerializer.Serialize(GetConfig(), _jsonOptions),
                "get_dht" => JsonSerializer.Serialize(GetDhtInfo(), _jsonOptions),
                "get_stats" => JsonSerializer.Serialize(GetStats(), _jsonOptions),
                "connect" => HandleConnect(root),
                "ping" => HandlePing(root),
                "chat" => HandleChat(root),
                "share" => HandleShare(root),
                "send_file" => HandleSendFile(root),
                "disconnect" => HandleDisconnect(root),
                "save_config" => HandleSaveConfig(root),
                "join_network" => HandleJoinNetwork(root),
                "create_network" => HandleCreateNetwork(root),
                "get_networks" => JsonSerializer.Serialize(GetKnownNetworks(), _jsonOptions),
                "remove_network" => HandleRemoveNetwork(root),
                "get_channels" => HandleGetChannels(root),
                "create_channel" => HandleCreateChannel(root),
                "get_messages" => HandleGetMessages(root),
                "send_message" => HandleSendMessage(root),
                "generate_invite" => HandleGenerateInvite(root),
                "get_invite_code" => GetInviteCode(),
                "import_invite" => HandleImportInvite(root),
                "delete_channel" => HandleDeleteChannel(root),
                "get_settings" => JsonSerializer.Serialize(GetSettings(), _jsonOptions),
                "update_settings" => HandleUpdateSettings(root),
                "get_dht_detail" => JsonSerializer.Serialize(GetDhtDetail(), _jsonOptions),
                "send_dm" => HandleSendDm(root),
                "get_dm" => HandleGetDm(root),
                "get_dm_conversations" => JsonSerializer.Serialize(GetDmConversations(), _jsonOptions),
                "invite_channel" => HandleInviteChannel(root),
                "ping_peer" => HandlePingPeer(root),
                "send_file_to_peer" => HandleSendFileToPeer(root),
                "get_roles" => HandleGetRoles(root),
                "promote_admin" => HandlePromoteAdmin(root),
                "demote_admin" => HandleDemoteAdmin(root),
                "kick_member" => HandleKickMember(root),
                "edit_message" => HandleEditMessage(root),
                "delete_message" => HandleDeleteMessage(root),
                "typing_indicator" => HandleTypingIndicator(root),
                "get_unread" => JsonSerializer.Serialize(new { unread = _node.ChannelStore.GetAllUnread() }, _jsonOptions),
                "mark_read" => HandleMarkRead(root),
                "search_messages" => HandleSearchMessages(root),
                "add_reaction" => HandleAddReaction(root),
                "remove_reaction" => HandleRemoveReaction(root),
                "pin_message" => HandlePinMessage(root),
                "unpin_message" => HandleUnpinMessage(root),
                "get_pinned" => HandleGetPinned(root),
                "get_transfers" => HandleGetTransfers(),
                "get_network_health" => JsonSerializer.Serialize(GetNetworkHealth(), _jsonOptions),
                "backup_network" => HandleBackupNetwork(),
                "restore_network" => HandleRestoreNetwork(root),
                "block_user" => HandleBlockUser(root),
                "unblock_user" => HandleUnblockUser(root),
                "update_network" => HandleUpdateNetwork(root),
                _ => JsonSerializer.Serialize(new { error = $"unknown action: {action}" }, _jsonOptions)
            };
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { error = ex.Message }, _jsonOptions);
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
        return JsonSerializer.Serialize(new { ok = true, message = $"Connecting to {address}" }, _jsonOptions);
    }

    private string HandlePing(JsonElement root)
    {
        var ip = root.GetProperty("ip").GetString() ?? "";
        _ = _node.SendDataAsync(ip, new byte[28]);
        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    private string HandleChat(JsonElement root)
    {
        var text = root.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(text))
            return GetCachedOrSerialize("no_text", new { error = "no text" });

        _ = Task.Run(async () =>
        {
            try { await _node.Chat!.SendAsync(text); }
            catch (Exception ex) { _logger.LogError(ex, "Chat send error"); }
        });
        return JsonSerializer.Serialize(new { ok = true, text }, _jsonOptions);
    }

    private string HandleShare(JsonElement root)
    {
        var filePath = root.TryGetProperty("path", out var p) ? p.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(filePath))
            return GetCachedOrSerialize("no_path", new { error = "no path" });

        _ = Task.Run(async () =>
        {
            try { await _node.FileShare!.ShareFileAsync(filePath); }
            catch (Exception ex) { _logger.LogError(ex, "Share error"); }
        });
        return JsonSerializer.Serialize(new { ok = true, path = filePath }, _jsonOptions);
    }

    private string HandleSendFile(JsonElement root)
    {
        var ip = root.TryGetProperty("ip", out var ipEl) ? ipEl.GetString() ?? "" : "";
        var path = root.TryGetProperty("path", out var pEl) ? pEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(ip) || string.IsNullOrEmpty(path))
            return GetCachedOrSerialize("ip_path_required", new { error = "ip and path required" });

        _ = Task.Run(async () =>
        {
            try { await _node.FileShare!.SendFileAsync(ip, path); }
            catch (Exception ex) { _logger.LogError(ex, "Send file error"); }
        });
        return JsonSerializer.Serialize(new { ok = true, ip, path }, _jsonOptions);
    }

    private string HandleDisconnect(JsonElement root)
    {
        var ip = root.TryGetProperty("ip", out var ipEl) ? ipEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(ip))
            return GetCachedOrSerialize("ip_required", new { error = "ip required" });

        _ = Task.Run(async () =>
        {
            try { await _node.DisconnectPeerAsync(ip); }
            catch (Exception ex) { _logger.LogError(ex, "Disconnect error"); }
        });
        return JsonSerializer.Serialize(new { ok = true, ip }, _jsonOptions);
    }

    private string HandleSaveConfig(JsonElement root)
    {
        try
        {
            PersistentConfig.Save(_node.Config);
            return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { error = ex.Message }, _jsonOptions);
        }
    }

    private string HandleJoinNetwork(JsonElement root)
    {
        var name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(name))
            return GetCachedOrSerialize("name_required", new { error = "name required" });

        _ = Task.Run(async () =>
        {
            try
            {
                _node.NetworkStore.Add(name);
                await _node.JoinNetworkAsync(name);
            }
            catch (Exception ex) { _logger.LogError(ex, "Join network error"); }
        });
        return JsonSerializer.Serialize(new { ok = true, name }, _jsonOptions);
    }

    private string HandleCreateNetwork(JsonElement root)
    {
        var name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(name))
            return GetCachedOrSerialize("name_required", new { error = "name required" });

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
        return JsonSerializer.Serialize(new { ok = true, name, virtualIp = _node.VirtualIp }, _jsonOptions);
    }

    private object GetKnownNetworks() => new
    {
        networks = _node.NetworkStore.Networks.ToList()
    };

    private string HandleRemoveNetwork(JsonElement root)
    {
        var name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(name))
            return GetCachedOrSerialize("name_required", new { error = "name required" });

        _node.NetworkStore.Remove(name);
        _logger.LogInformation("Removed network: {Network}", name);
        return JsonSerializer.Serialize(new { ok = true, name }, _jsonOptions);
    }

    private string HandleGetChannels(JsonElement root)
    {
        var network = root.TryGetProperty("network", out var n) ? n.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        var channels = _node.ChannelStore.GetChannels(network);
        return JsonSerializer.Serialize(new { channels = channels.Select(c => new { c.Id, c.Name, c.Type, c.CreatedAt }) }, _jsonOptions);
    }

    private string HandleCreateChannel(JsonElement root)
    {
        var name = root.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
        var type = root.TryGetProperty("type", out var tEl) ? tEl.GetString() ?? "text" : "text";
        var network = root.TryGetProperty("network", out var netEl) ? netEl.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        if (string.IsNullOrEmpty(name)) return _staticJsonCache["name_required"];
        var ch = _node.ChannelStore.CreateChannel(network, name, type);
        _ = BroadcastEventAsync("channel_created", new { ch.Id, ch.Name, ch.Type, network });
        return JsonSerializer.Serialize(new { ok = true, ch.Id, ch.Name, ch.Type }, _jsonOptions);
    }

    private string HandleGetMessages(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "general" : "general";
        var limit = root.TryGetProperty("limit", out var lEl) ? lEl.GetInt32() : 50;
        var messages = _node.ChannelStore.GetMessages(channelId, limit);
        _node.ChannelStore.MarkAsRead(channelId);
        return JsonSerializer.Serialize(new { messages = messages.Select(m => new { m.Id, m.ChannelId, m.SenderIp, m.SenderName, m.Text, m.Timestamp, m.IsEdited, m.IsPinned, m.ReplyToId, Reactions = m.Reactions }) }, _jsonOptions);
    }

    private string HandleSendMessage(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "general" : "general";
        var text = root.TryGetProperty("text", out var tEl) ? tEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(text)) return _staticJsonCache["no_text"];

        var msg = new P2pVpnDht.Core.ChannelMessage
        {
            ChannelId = channelId,
            SenderIp = _node.VirtualIp,
            SenderName = "You",
            Text = text
        };
        _node.ChannelStore.AddMessage(channelId, msg);

        if (_node.Chat != null)
        {
            _ = Task.Run(async () =>
            {
                try { await _node.Chat.SendAsync($"[{channelId}] {text}"); }
                catch (Exception ex) { _logger.LogError(ex, "Channel message send error"); }
            });
        }

        _ = BroadcastEventAsync("channel_message", new { msg.Id, msg.ChannelId, msg.SenderIp, msg.SenderName, msg.Text, msg.Timestamp });
        return JsonSerializer.Serialize(new { ok = true, msg.Id }, _jsonOptions);
    }

    private string HandleGenerateInvite(JsonElement root)
    {
        var network = root.TryGetProperty("network", out var nEl) ? nEl.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        var endpoint = _node.ExternalEndpoint?.ToString() ?? $"127.0.0.1:{_node.Config.UdpPort}";
        var code = InviteFile.GenerateShareCode(network, endpoint);
        var inviteData = InviteFile.Generate(network, endpoint);
        var invitePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Constants.AppDataFolder, "invites", $"{network}.p2pvpn");
        Directory.CreateDirectory(Path.GetDirectoryName(invitePath)!);
        InviteFile.SaveToFile(invitePath, inviteData);
        return JsonSerializer.Serialize(new { ok = true, code, path = invitePath, network, endpoint }, _jsonOptions);
    }

    private string GetInviteCode()
    {
        var network = _node.Config.NetworkName;
        var endpoint = _node.ExternalEndpoint?.ToString() ?? $"127.0.0.1:{_node.Config.UdpPort}";
        var code = InviteFile.GenerateShareCode(network, endpoint);
        return JsonSerializer.Serialize(new { ok = true, code, network, endpoint }, _jsonOptions);
    }

    private string HandleImportInvite(JsonElement root)
    {
        var code = root.TryGetProperty("code", out var cEl) ? cEl.GetString() ?? "" : "";
        var filePath = root.TryGetProperty("path", out var pEl) ? pEl.GetString() ?? "" : "";

        if (!string.IsNullOrEmpty(filePath))
        {
            var data = InviteFile.LoadFromFile(filePath);
            if (data == null) return _staticJsonCache["no_path"];
            var parsed = InviteFile.Parse(data);
            if (parsed == null) return JsonSerializer.Serialize(new { error = "Invalid or corrupted invite file" }, _jsonOptions);
            _ = Task.Run(async () =>
            {
                try
                {
                    _node.NetworkStore.Add(parsed.Value.Network);
                    var parts = parsed.Value.Endpoint.Split(':');
                    if (parts.Length == 2 && int.TryParse(parts[1], out var port))
                    {
                        var ep = new IPEndPoint(IPAddress.Parse(parts[0]), port);
                        await _node.Dht.BootstrapAsync(ep, CancellationToken.None);
                    }
                }
                catch (Exception ex) { _logger.LogError(ex, "Import invite error"); }
            });
            return JsonSerializer.Serialize(new { ok = true, parsed.Value.Network, parsed.Value.Endpoint }, _jsonOptions);
        }

        if (!string.IsNullOrEmpty(code))
        {
            // Support formats: "P2PVPN:network:ip:port" or "network:ip:port" or "ip:port"
            var cleanCode = code.Trim();
            if (cleanCode.StartsWith("P2PVPN:"))
                cleanCode = cleanCode[7..];

            string? network = null;
            string endpoint;

            var parts = cleanCode.Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 3)
            {
                network = parts[0];
                endpoint = $"{parts[1]}:{parts[2]}";
            }
            else if (parts.Length == 2 && int.TryParse(parts[^1], out _))
            {
                endpoint = cleanCode;
            }
            else
            {
                return JsonSerializer.Serialize(new { error = "Invalid code format. Expected: P2PVPN:network:ip:port or ip:port" }, _jsonOptions);
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    if (network != null) _node.NetworkStore.Add(network);
                    var epParts = endpoint.Split(':');
                    if (epParts.Length == 2 && int.TryParse(epParts[1], out var port))
                    {
                        var ep = new IPEndPoint(IPAddress.Parse(epParts[0]), port);
                        _logger.LogInformation("Connecting to invite endpoint: {Endpoint}", ep);
                        await _node.Dht.BootstrapAsync(ep, CancellationToken.None);
                    }
                }
                catch (Exception ex) { _logger.LogError(ex, "Import code error"); }
            });
            return JsonSerializer.Serialize(new { ok = true, network, endpoint }, _jsonOptions);
        }

        return JsonSerializer.Serialize(new { error = "Provide code or path" }, _jsonOptions);
    }

    private string HandleDeleteChannel(JsonElement root)
    {
        var network = root.TryGetProperty("network", out var nEl) ? nEl.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(channelId)) return _staticJsonCache["name_required"];
        var ok = _node.ChannelStore.DeleteChannel(network, channelId);
        if (ok) _ = BroadcastEventAsync("channel_deleted", new { channelId, network });
        return JsonSerializer.Serialize(new { ok }, _jsonOptions);
    }

    private object GetSettings() => new
    {
        displayName = _node.ContactStore.MyProfile.DisplayName,
        avatarColor = _node.ContactStore.MyProfile.AvatarColor,
        statusText = _node.ContactStore.MyProfile.StatusText,
        statusEmoji = _node.ContactStore.MyProfile.StatusEmoji,
        userStatus = _node.ContactStore.MyProfile.UserStatus,
        nodeId = _node.NodeIdHex,
        virtualIp = _node.VirtualIp,
        network = _node.Config.NetworkName,
        udpPort = _node.Config.UdpPort,
        mtu = _node.Config.Mtu,
        enableChat = _node.Config.EnableChat,
        enableFileSharing = _node.Config.EnableFileSharing,
        enableNatTraversal = _node.Config.EnableNatTraversal,
        enableEncryption = _node.Config.EnableEncryption,
        dhtRefreshInterval = _node.Config.DhtRefreshIntervalSec,
        pexInterval = _node.Config.PexIntervalSec,
        maxPeers = _node.Config.MaxPeers,
        debugLogging = _node.Config.DebugLogging
    };

    private string HandleUpdateSettings(JsonElement root)
    {
        var name = root.TryGetProperty("displayName", out var dn) ? dn.GetString() : null;
        var color = root.TryGetProperty("avatarColor", out var ac) ? ac.GetString() : null;
        var statusText = root.TryGetProperty("statusText", out var st) ? st.GetString() : null;
        var statusEmoji = root.TryGetProperty("statusEmoji", out var se) ? se.GetString() : null;
        var userStatus = root.TryGetProperty("userStatus", out var us) ? us.GetString() : null;

        if (name != null || color != null || statusText != null || statusEmoji != null)
            _node.ContactStore.SetMyProfile(_node.NodeIdHex,
                name ?? _node.ContactStore.MyProfile.DisplayName,
                color, statusText, statusEmoji);

        if (userStatus != null)
            _node.ContactStore.SetUserStatus(userStatus);

        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    private object GetDhtDetail() => new
    {
        peerCount = _node.Dht.PeerCount,
        connections = _node.PeerCount,
        activeConnections = _node.Connections.Values.Count(c => c.IsAlive),
        bytesSent = _node.BytesSent,
        bytesReceived = _node.BytesReceived,
        packetsSent = _node.PacketsSent,
        packetsReceived = _node.PacketsReceived,
        uptime = (long)_node.Uptime.TotalSeconds,
        virtualIp = _node.VirtualIp,
        nodeId = _node.NodeIdHex,
        network = _node.Config.NetworkName,
        udpPort = _node.Config.UdpPort,
        externalEndpoint = _node.ExternalEndpoint?.ToString(),
        peers = _node.Dht.GetKnownPeers().Select(p => new
        {
            nodeId = Convert.ToHexString(p.NodeId)[..16],
            endpoint = p.Endpoint.ToString(),
            isAlive = p.IsAlive,
            lastSeen = p.LastSeen
        }).ToList()
    };

    private string HandleSendDm(JsonElement root)
    {
        var targetIp = root.TryGetProperty("targetIp", out var tEl) ? tEl.GetString() ?? "" : "";
        var text = root.TryGetProperty("text", out var tEl2) ? tEl2.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(targetIp) || string.IsNullOrEmpty(text))
            return JsonSerializer.Serialize(new { error = "targetIp and text required" }, _jsonOptions);

        if (_node.ContactStore.IsBlocked(targetIp))
            return JsonSerializer.Serialize(new { error = "User is blocked" }, _jsonOptions);

        var dm = new DirectMessage
        {
            SenderIp = _node.VirtualIp,
            SenderNodeId = _node.NodeIdHex,
            SenderName = _node.ContactStore.MyProfile.DisplayName,
            ReceiverIp = targetIp,
            Text = text
        };
        _node.ChannelStore.AddDirectMessage(dm);

        var targetConn = _node.Connections.Values.FirstOrDefault(c => c.VirtualIp == targetIp);
        if (targetConn != null)
        {
            var msgBytes = System.Text.Encoding.UTF8.GetBytes(text);
            var packet = new byte[1 + 1 + msgBytes.Length];
            packet[0] = 0x04;
            packet[1] = 0x01;
            msgBytes.CopyTo(packet, 2);
            _ = _node.SendMessageToPeerAsync(targetConn.Record.Endpoint, packet);
        }

        _ = BroadcastEventAsync("dm_received", new { dm.Id, dm.SenderIp, dm.SenderName, dm.ReceiverIp, dm.Text, dm.Timestamp });
        return JsonSerializer.Serialize(new { ok = true, dm.Id }, _jsonOptions);
    }

    private string HandleGetDm(JsonElement root)
    {
        var otherIp = root.TryGetProperty("otherIp", out var oEl) ? oEl.GetString() ?? "" : "";
        var limit = root.TryGetProperty("limit", out var lEl) ? lEl.GetInt32() : 50;
        if (string.IsNullOrEmpty(otherIp))
            return JsonSerializer.Serialize(new { error = "otherIp required" }, _jsonOptions);

        var messages = _node.ChannelStore.GetDirectMessages(_node.VirtualIp, otherIp, limit);
        _node.ChannelStore.MarkDmAsRead(otherIp);
        return JsonSerializer.Serialize(new { messages = messages.Select(m => new { m.Id, m.SenderIp, m.SenderNodeId, m.SenderName, m.ReceiverIp, m.Text, m.Timestamp }) }, _jsonOptions);
    }

    private object GetDmConversations()
    {
        var conversations = _node.ChannelStore.GetDmConversations(_node.VirtualIp);
        return new { conversations = conversations.Select(ip => new { ip, name = _node.ContactStore.GetDisplayName("", ip) }) };
    }

    private string HandleInviteChannel(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "general" : "general";
        var network = root.TryGetProperty("network", out var nEl) ? nEl.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        var channel = _node.ChannelStore.GetChannel(network, channelId);
        if (channel == null) return JsonSerializer.Serialize(new { error = "Channel not found" }, _jsonOptions);
        var code = InviteFile.GenerateShareCode($"{network}/#{channel.Name}", _node.ExternalEndpoint?.ToString() ?? $"127.0.0.1:{_node.Config.UdpPort}");
        return JsonSerializer.Serialize(new { ok = true, code, channel = channel.Name, network }, _jsonOptions);
    }

    private string HandlePingPeer(JsonElement root)
    {
        var ip = root.TryGetProperty("ip", out var ipEl) ? ipEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(ip)) return _staticJsonCache["ip_required"];
        _ = _node.SendDataAsync(ip, new byte[Constants.PingPayloadSize]);
        return JsonSerializer.Serialize(new { ok = true, ip }, _jsonOptions);
    }

    private string HandleSendFileToPeer(JsonElement root)
    {
        var ip = root.TryGetProperty("ip", out var ipEl) ? ipEl.GetString() ?? "" : "";
        var path = root.TryGetProperty("path", out var pEl) ? pEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(ip) || string.IsNullOrEmpty(path))
            return _staticJsonCache["ip_path_required"];
        _ = Task.Run(async () =>
        {
            try { await _node.FileShare!.SendFileAsync(ip, path); }
            catch (Exception ex) { _logger.LogError(ex, "Send file to peer error"); }
        });
        return JsonSerializer.Serialize(new { ok = true, ip, path }, _jsonOptions);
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

    private object GetPeers() => _node.Connections
        .Where(kv => kv.Value.Record.NodeId.Any(b => b != 0))
        .Select(kv => new
    {
        nodeId = kv.Key[..Constants.NodeIdDisplayLength],
        virtualIp = kv.Value.VirtualIp,
        endpoint = kv.Value.Record.Endpoint.ToString(),
        isAlive = kv.Value.IsAlive,
        connectedAt = kv.Value.ConnectedAt,
        latencyMs = kv.Value.LastLatencyMs,
        jitterMs = kv.Value.JitterMs,
        packetLoss = kv.Value.PacketLossPercent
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
            nodeId = Convert.ToHexString(p.NodeId)[..Constants.NodeIdDisplayLength],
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
        _ = BroadcastEventAsync("stats_update", GetStats());
    }

    private ValueTask BroadcastEventAsync(string eventType, object data)
    {
        var json = JsonSerializer.Serialize(new
        {
            @event = eventType,
            data,
            timestamp = DateTime.UtcNow
        }, _jsonOptions);

        var bytes = Encoding.UTF8.GetBytes(json);

        WebSocket[] snapshot;
        lock (_clientsLock)
        {
            snapshot = _clients.ToArray();
        }

        foreach (var ws in snapshot)
        {
            if (ws.State != WebSocketState.Open) continue;
            try
            {
                var sendTask = ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
                    sendTask.Wait(Constants.BroadcastWaitTimeoutMs);
            }
            catch { }
        }

        return ValueTask.CompletedTask;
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

    private string HandleGetRoles(JsonElement root)
    {
        var network = root.TryGetProperty("network", out var nEl) ? nEl.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        var roles = _node.RoleStore.GetNetworkRoles(network);
        return JsonSerializer.Serialize(new { roles = roles.Select(r => new { r.Key, Role = r.Value.ToString() }) }, _jsonOptions);
    }

    private string HandlePromoteAdmin(JsonElement root)
    {
        var nodeId = root.TryGetProperty("nodeId", out var nEl) ? nEl.GetString() ?? "" : "";
        var network = root.TryGetProperty("network", out var netEl) ? netEl.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        if (string.IsNullOrEmpty(nodeId)) return _staticJsonCache["name_required"];
        if (!_node.RoleStore.CanPromoteMember(network, _node.NodeIdHex, nodeId))
            return JsonSerializer.Serialize(new { error = "Insufficient permissions" }, _jsonOptions);
        _node.RoleStore.SetRole(network, nodeId, NetworkRole.Admin);
        _ = BroadcastEventAsync("role_changed", new { network, nodeId, role = "Admin" });
        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    private string HandleDemoteAdmin(JsonElement root)
    {
        var nodeId = root.TryGetProperty("nodeId", out var nEl) ? nEl.GetString() ?? "" : "";
        var network = root.TryGetProperty("network", out var netEl) ? netEl.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        if (string.IsNullOrEmpty(nodeId)) return _staticJsonCache["name_required"];
        if (!_node.RoleStore.CanDemoteMember(network, _node.NodeIdHex, nodeId))
            return JsonSerializer.Serialize(new { error = "Insufficient permissions" }, _jsonOptions);
        _node.RoleStore.SetRole(network, nodeId, NetworkRole.Member);
        _ = BroadcastEventAsync("role_changed", new { network, nodeId, role = "Member" });
        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    private string HandleKickMember(JsonElement root)
    {
        var ip = root.TryGetProperty("ip", out var ipEl) ? ipEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(ip)) return _staticJsonCache["ip_required"];
        _ = _node.DisconnectPeerAsync(ip);
        _ = BroadcastEventAsync("member_kicked", new { ip });
        return JsonSerializer.Serialize(new { ok = true, ip }, _jsonOptions);
    }

    private string HandleEditMessage(JsonElement root)
    {
        var messageId = root.TryGetProperty("messageId", out var mEl) ? mEl.GetString() ?? "" : "";
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        var text = root.TryGetProperty("text", out var tEl) ? tEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(messageId) || string.IsNullOrEmpty(channelId) || string.IsNullOrEmpty(text))
            return JsonSerializer.Serialize(new { error = "messageId, channelId, and text required" }, _jsonOptions);
        _node.ChannelStore.EditMessage(channelId, messageId, text);
        _ = BroadcastEventAsync("message_edited", new { messageId, channelId, text });
        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    private string HandleDeleteMessage(JsonElement root)
    {
        var messageId = root.TryGetProperty("messageId", out var mEl) ? mEl.GetString() ?? "" : "";
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(messageId) || string.IsNullOrEmpty(channelId))
            return JsonSerializer.Serialize(new { error = "messageId and channelId required" }, _jsonOptions);
        _node.ChannelStore.DeleteMessage(channelId, messageId);
        _ = BroadcastEventAsync("message_deleted", new { messageId, channelId });
        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    private string HandleTypingIndicator(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        _node.Chat?.HandleTypingIndicator(_node.VirtualIp, channelId);
        _ = BroadcastEventAsync("typing", new { ip = _node.VirtualIp, name = _node.ContactStore.MyProfile.DisplayName, channelId });
        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    private string HandleMarkRead(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        var dmWith = root.TryGetProperty("dmWith", out var dEl) ? dEl.GetString() : null;
        if (!string.IsNullOrEmpty(channelId))
            _node.ChannelStore.MarkAsRead(channelId);
        else if (dmWith != null)
            _node.ChannelStore.MarkDmAsRead(dmWith);
        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    private string HandleSearchMessages(JsonElement root)
    {
        var query = root.TryGetProperty("query", out var qEl) ? qEl.GetString() ?? "" : "";
        var limit = root.TryGetProperty("limit", out var lEl) ? lEl.GetInt32() : 50;
        if (string.IsNullOrEmpty(query) || query.Length < 2)
            return JsonSerializer.Serialize(new { messages = Array.Empty<object>() }, _jsonOptions);

        var messages = _node.ChannelStore.SearchMessages(_node.Config.NetworkName, query, limit);
        return JsonSerializer.Serialize(new { messages = messages.Select(m => new { m.Id, m.ChannelId, m.SenderIp, m.SenderName, m.Text, m.Timestamp }) }, _jsonOptions);
    }

    private string HandleAddReaction(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        var messageId = root.TryGetProperty("messageId", out var mEl) ? mEl.GetString() ?? "" : "";
        var emoji = root.TryGetProperty("emoji", out var eEl) ? eEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(channelId) || string.IsNullOrEmpty(messageId) || string.IsNullOrEmpty(emoji))
            return JsonSerializer.Serialize(new { error = "channelId, messageId, and emoji required" }, _jsonOptions);
        var ok = _node.ChannelStore.AddReaction(channelId, messageId, emoji, _node.VirtualIp);
        if (ok) _ = BroadcastEventAsync("reaction_added", new { channelId, messageId, emoji, ip = _node.VirtualIp });
        return JsonSerializer.Serialize(new { ok }, _jsonOptions);
    }

    private string HandleRemoveReaction(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        var messageId = root.TryGetProperty("messageId", out var mEl) ? mEl.GetString() ?? "" : "";
        var emoji = root.TryGetProperty("emoji", out var eEl) ? eEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(channelId) || string.IsNullOrEmpty(messageId) || string.IsNullOrEmpty(emoji))
            return JsonSerializer.Serialize(new { error = "channelId, messageId, and emoji required" }, _jsonOptions);
        var ok = _node.ChannelStore.RemoveReaction(channelId, messageId, emoji, _node.VirtualIp);
        if (ok) _ = BroadcastEventAsync("reaction_removed", new { channelId, messageId, emoji, ip = _node.VirtualIp });
        return JsonSerializer.Serialize(new { ok }, _jsonOptions);
    }

    private string HandlePinMessage(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        var messageId = root.TryGetProperty("messageId", out var mEl) ? mEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(channelId) || string.IsNullOrEmpty(messageId))
            return JsonSerializer.Serialize(new { error = "channelId and messageId required" }, _jsonOptions);
        var ok = _node.ChannelStore.PinMessage(channelId, messageId);
        return JsonSerializer.Serialize(new { ok }, _jsonOptions);
    }

    private string HandleUnpinMessage(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        var messageId = root.TryGetProperty("messageId", out var mEl) ? mEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(channelId) || string.IsNullOrEmpty(messageId))
            return JsonSerializer.Serialize(new { error = "channelId and messageId required" }, _jsonOptions);
        var ok = _node.ChannelStore.UnpinMessage(channelId, messageId);
        return JsonSerializer.Serialize(new { ok }, _jsonOptions);
    }

    private string HandleGetPinned(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "general" : "general";
        var messages = _node.ChannelStore.GetPinnedMessages(channelId);
        return JsonSerializer.Serialize(new { messages = messages.Select(m => new { m.Id, m.ChannelId, m.SenderIp, m.SenderName, m.Text, m.Timestamp, Reactions = m.Reactions }) }, _jsonOptions);
    }

    private string HandleGetTransfers()
    {
        if (_node.FileShare == null)
            return JsonSerializer.Serialize(new { transfers = Array.Empty<object>() }, _jsonOptions);
        var transfers = _node.FileShare.ActiveTransfers.Select(t => new
        {
            t.Id, t.FileName, t.FileSize, t.BytesTransferred, t.Progress, Status = t.Status.ToString(), t.TargetIp
        }).ToList();
        return JsonSerializer.Serialize(new { transfers }, _jsonOptions);
    }

    private object GetNetworkHealth() => new
    {
        nodeId = _node.NodeIdHex,
        virtualIp = _node.VirtualIp,
        network = _node.Config.NetworkName,
        uptime = (long)_node.Uptime.TotalSeconds,
        bytesSent = _node.BytesSent,
        bytesReceived = _node.BytesReceived,
        packetsSent = _node.PacketsSent,
        packetsReceived = _node.PacketsReceived,
        handshakeCount = _node.HandshakeCount,
        peerCount = _node.PeerCount,
        dhtCount = _node.Dht.PeerCount,
        activeConnections = _node.Connections.Values.Count(c => c.IsAlive),
        avgLatency = _node.Connections.Values.Where(c => c.IsAlive && c.LastLatencyMs > 0).Select(c => c.LastLatencyMs).DefaultIfEmpty(0).Average(),
        avgPacketLoss = _node.Connections.Values.Where(c => c.IsAlive).Select(c => c.PacketLossPercent).DefaultIfEmpty(0).Average(),
        externalEndpoint = _node.ExternalEndpoint?.ToString(),
        channels = _node.ChannelStore.GetChannels(_node.Config.NetworkName).Count,
        totalMessages = _node.ChannelStore.GetChannels(_node.Config.NetworkName)
            .Sum(ch => _node.ChannelStore.GetMessages(ch.Id, 9999).Count)
    };

    private string HandleBackupNetwork()
    {
        var network = _node.Config.NetworkName;
        var backup = new
        {
            version = 1,
            exported = DateTime.UtcNow,
            network,
            channels = _node.ChannelStore.GetChannels(network).Select(ch => new { ch.Id, ch.Name, ch.Type }),
            contacts = _node.ContactStore.GetContacts().Select(c => new { c.NodeId, c.DisplayName, c.AvatarColor, c.IsFriend }),
            profile = new { _node.ContactStore.MyProfile.DisplayName, _node.ContactStore.MyProfile.AvatarColor, _node.ContactStore.MyProfile.StatusText },
            settings = GetSettings()
        };
        var backupDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Constants.AppDataFolder, "backups");
        Directory.CreateDirectory(backupDir);
        var path = Path.Combine(backupDir, $"{network}_{DateTime.UtcNow:yyyyMMdd_HHmmss}.p2pvpn-backup");
        var json = JsonSerializer.Serialize(backup, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
        return JsonSerializer.Serialize(new { ok = true, path }, _jsonOptions);
    }

    private string HandleRestoreNetwork(JsonElement root)
    {
        var path = root.TryGetProperty("path", out var pEl) ? pEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return JsonSerializer.Serialize(new { error = "Backup file not found" }, _jsonOptions);

        try
        {
            var json = File.ReadAllText(path);
            var backup = JsonSerializer.Deserialize<JsonElement>(json);
            var network = backup.GetProperty("network").GetString() ?? "";

            if (backup.TryGetProperty("channels", out var channelsArr))
            {
                foreach (var ch in channelsArr.EnumerateArray())
                {
                    var chName = ch.GetProperty("name").GetString() ?? "";
                    var chType = ch.TryGetProperty("type", out var tEl) ? tEl.GetString() ?? "text" : "text";
                    if (!string.IsNullOrEmpty(chName))
                        _node.ChannelStore.CreateChannel(network, chName, chType);
                }
            }

            if (backup.TryGetProperty("contacts", out var contactsArr))
            {
                foreach (var c in contactsArr.EnumerateArray())
                {
                    var nodeId = c.TryGetProperty("nodeId", out var nEl) ? nEl.GetString() ?? "" : "";
                    var displayName = c.TryGetProperty("displayName", out var dEl) ? dEl.GetString() ?? "" : "";
                    var avatarColor = c.TryGetProperty("avatarColor", out var aEl) ? aEl.GetString() : null;
                    if (!string.IsNullOrEmpty(nodeId))
                        _node.ContactStore.GetOrCreateContact(nodeId, "", displayName);
                    if (avatarColor != null)
                        _node.ContactStore.SetMyProfile(nodeId, displayName, avatarColor);
                }
            }

            return JsonSerializer.Serialize(new { ok = true, network }, _jsonOptions);
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { error = $"Restore failed: {ex.Message}" }, _jsonOptions);
        }
    }

    private string HandleBlockUser(JsonElement root)
    {
        var nodeId = root.TryGetProperty("nodeId", out var nEl) ? nEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(nodeId)) return _staticJsonCache["name_required"];
        _node.ContactStore.GetOrCreateContact(nodeId, "");
        _node.ContactStore.ToggleBlock(nodeId);
        return JsonSerializer.Serialize(new { ok = true, blocked = _node.ContactStore.IsBlocked(nodeId) }, _jsonOptions);
    }

    private string HandleUnblockUser(JsonElement root)
    {
        var nodeId = root.TryGetProperty("nodeId", out var nEl) ? nEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(nodeId)) return _staticJsonCache["name_required"];
        if (_node.ContactStore.IsBlocked(nodeId))
            _node.ContactStore.ToggleBlock(nodeId);
        return JsonSerializer.Serialize(new { ok = true, blocked = false }, _jsonOptions);
    }

    private string HandleUpdateNetwork(JsonElement root)
    {
        var name = root.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
        var description = root.TryGetProperty("description", out var dEl) ? dEl.GetString() : null;
        var maxMembers = root.TryGetProperty("maxMembers", out var mEl) ? mEl.GetInt32() : 0;
        var encryption = root.TryGetProperty("enableEncryption", out var eEl) ? (bool?)eEl.GetBoolean() : null;

        if (!string.IsNullOrEmpty(name))
        {
            _node.NetworkStore.Add(name);
        }

        if (description != null || maxMembers > 0 || encryption.HasValue)
        {
            _logger.LogInformation("Network settings updated: description={Desc}, maxMembers={Max}, encryption={Enc}", description, maxMembers, encryption);
        }

        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }
}
