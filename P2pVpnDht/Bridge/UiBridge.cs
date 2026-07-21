using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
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
    private readonly ActionHandlers _actionHandlers;
    private readonly DataProviders _dataProviders;
    private CancellationTokenSource? _cts;

    private readonly string _authToken;
    private readonly ConcurrentDictionary<string, bool> _authenticatedClients = new();

    public UiBridge(Node node, int port, ILogger logger)
    {
        _node = node;
        _logger = logger;
        _port = port;
        _httpListener = new HttpListener();
        _httpListener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _jsonOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        CacheStaticResponses();

        var randomBytes = new byte[32];
        RandomNumberGenerator.Fill(randomBytes);
        _authToken = Convert.ToHexString(randomBytes).ToLower();

        _dataProviders = new DataProviders(node, _jsonOptions);
        _actionHandlers = new ActionHandlers(node, logger, _jsonOptions, _staticJsonCache, BroadcastEventAsync, _dataProviders);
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
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Error in stats broadcast loop");
                }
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
        _authenticatedClients[ws.Id.ToString()] = false;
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
                    var response = ProcessMessage(message, ws);
                    if (response != null)
                    {
                        var bytes = Encoding.UTF8.GetBytes(response);
                        await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WebSocket client handler error");
        }
        finally
        {
            _authenticatedClients.TryRemove(ws.Id.ToString(), out _);
            lock (_clientsLock)
                _clients.Remove(ws);
            try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch (Exception ex) { _logger.LogWarning(ex, "Failed to close WebSocket"); }
        }
    }

    private async Task HandleHttpAsync(HttpListenerContext context, CancellationToken ct)
    {
        var path = context.Request.Url?.AbsolutePath ?? "/";

        if (path.StartsWith("/api/"))
        {
            if (!ValidateAuthentication(context.Request))
            {
                context.Response.StatusCode = 401;
                context.Response.Headers.Add("Access-Control-Allow-Origin", Constants.CorsWildcard);
                var json = JsonSerializer.Serialize(new { error = "Unauthorized" }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                var bytes = Encoding.UTF8.GetBytes(json);
                await context.Response.OutputStream.WriteAsync(bytes, ct);
                context.Response.Close();
                return;
            }

            object responseObj = path switch
            {
                "/api/status" => _dataProviders.GetStatus(),
                "/api/peers" => _dataProviders.GetPeers(),
                "/api/config" => _dataProviders.GetConfig(),
                "/api/dht" => _dataProviders.GetDhtInfo(),
                "/api/stats" => _dataProviders.GetStats(),
                "/api/networks" => _dataProviders.GetKnownNetworks(),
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

        var distDir = Path.Combine(AppContext.BaseDirectory, "wwwroot");

        var filePath = path == "/" ? "index.html" : path.TrimStart('/');
        var fullPath = Path.Combine(distDir, filePath);

        if (File.Exists(fullPath))
        {
            if (!ValidateAuthentication(context.Request) && !path.StartsWith("/health"))
            {
                context.Response.StatusCode = 401;
                context.Response.Headers.Add("Access-Control-Allow-Origin", Constants.CorsWildcard);
                var json = JsonSerializer.Serialize(new { error = "Unauthorized" }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                var bytes = Encoding.UTF8.GetBytes(json);
                await context.Response.OutputStream.WriteAsync(bytes, ct);
                context.Response.Close();
                return;
            }

            var contentType = StaticFileHelper.GetContentType(fullPath);

            var fileBytes = await File.ReadAllBytesAsync(fullPath, ct);
            context.Response.ContentType = contentType;
            context.Response.ContentLength64 = fileBytes.Length;
            context.Response.Headers.Add("Access-Control-Allow-Origin", Constants.CorsWildcard);
            await context.Response.OutputStream.WriteAsync(fileBytes, ct);
            context.Response.Close();
        }
        else
        {
            if (!ValidateAuthentication(context.Request) && !path.StartsWith("/health"))
            {
                context.Response.StatusCode = 401;
                context.Response.Headers.Add("Access-Control-Allow-Origin", Constants.CorsWildcard);
                var json = JsonSerializer.Serialize(new { error = "Unauthorized" }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                var bytes = Encoding.UTF8.GetBytes(json);
                await context.Response.OutputStream.WriteAsync(bytes, ct);
                context.Response.Close();
                return;
            }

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

    private string? ProcessMessage(string message, WebSocket ws)
    {
        try
        {
            var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            var action = root.GetProperty("action").GetString() ?? "";

            if (action == "authenticate")
            {
                var token = root.TryGetProperty("token", out var t) ? t.GetString() ?? "" : "";
                if (token == _authToken)
                {
                    _authenticatedClients[ws.Id.ToString()] = true;
                    return JsonSerializer.Serialize(new { ok = true, message = "Authenticated" }, _jsonOptions);
                }
                return JsonSerializer.Serialize(new { error = "Invalid token" }, _jsonOptions);
            }

            bool isWebSocketAuthenticated = _authenticatedClients.GetValueOrDefault(ws.Id.ToString(), false);
            if (!isWebSocketAuthenticated && action != "authenticate")
            {
                return JsonSerializer.Serialize(new { error = "Unauthorized. Please authenticate first." }, _jsonOptions);
            }

            return action switch
            {
                "get_status" => JsonSerializer.Serialize(_dataProviders.GetStatus(), _jsonOptions),
                "get_peers" => JsonSerializer.Serialize(_dataProviders.GetPeers(), _jsonOptions),
                "get_config" => JsonSerializer.Serialize(_dataProviders.GetConfig(), _jsonOptions),
                "get_dht" => JsonSerializer.Serialize(_dataProviders.GetDhtInfo(), _jsonOptions),
                "get_stats" => JsonSerializer.Serialize(_dataProviders.GetStats(), _jsonOptions),
                "get_networks" => JsonSerializer.Serialize(_dataProviders.GetKnownNetworks(), _jsonOptions),
                "get_settings" => JsonSerializer.Serialize(_dataProviders.GetSettings(), _jsonOptions),
                "get_dht_detail" => JsonSerializer.Serialize(_dataProviders.GetDhtDetail(), _jsonOptions),
                "get_dm_conversations" => JsonSerializer.Serialize(_dataProviders.GetDmConversations(), _jsonOptions),
                "get_invite_code" => _dataProviders.GetInviteCode(),
                "get_network_health" => JsonSerializer.Serialize(_dataProviders.GetNetworkHealth(), _jsonOptions),
                "get_unread" => JsonSerializer.Serialize(_dataProviders.GetUnread(), _jsonOptions),

                "connect" => _actionHandlers.HandleConnect(root),
                "ping" => _actionHandlers.HandlePing(root),
                "chat" => _actionHandlers.HandleChat(root),
                "share" => _actionHandlers.HandleShare(root),
                "send_file" => _actionHandlers.HandleSendFile(root),
                "disconnect" => _actionHandlers.HandleDisconnect(root),
                "save_config" => _actionHandlers.HandleSaveConfig(root),
                "join_network" => _actionHandlers.HandleJoinNetwork(root),
                "create_network" => _actionHandlers.HandleCreateNetwork(root),
                "remove_network" => _actionHandlers.HandleRemoveNetwork(root),
                "get_channels" => _actionHandlers.HandleGetChannels(root),
                "create_channel" => _actionHandlers.HandleCreateChannel(root),
                "delete_channel" => _actionHandlers.HandleDeleteChannel(root),
                "get_messages" => _actionHandlers.HandleGetMessages(root),
                "send_message" => _actionHandlers.HandleSendMessage(root),
                "generate_invite" => _actionHandlers.HandleGenerateInvite(root),
                "import_invite" => _actionHandlers.HandleImportInvite(root),
                "update_settings" => _actionHandlers.HandleUpdateSettings(root),
                "send_dm" => _actionHandlers.HandleSendDm(root),
                "get_dm" => _actionHandlers.HandleGetDm(root),
                "invite_channel" => _actionHandlers.HandleInviteChannel(root),
                "ping_peer" => _actionHandlers.HandlePingPeer(root),
                "send_file_to_peer" => _actionHandlers.HandleSendFileToPeer(root),
                "get_roles" => _actionHandlers.HandleGetRoles(root),
                "promote_admin" => _actionHandlers.HandlePromoteAdmin(root),
                "demote_admin" => _actionHandlers.HandleDemoteAdmin(root),
                "kick_member" => _actionHandlers.HandleKickMember(root),
                "edit_message" => _actionHandlers.HandleEditMessage(root),
                "delete_message" => _actionHandlers.HandleDeleteMessage(root),
                "typing_indicator" => _actionHandlers.HandleTypingIndicator(root),
                "mark_read" => _actionHandlers.HandleMarkRead(root),
                "search_messages" => _actionHandlers.HandleSearchMessages(root),
                "add_reaction" => _actionHandlers.HandleAddReaction(root),
                "remove_reaction" => _actionHandlers.HandleRemoveReaction(root),
                "pin_message" => _actionHandlers.HandlePinMessage(root),
                "unpin_message" => _actionHandlers.HandleUnpinMessage(root),
                "get_pinned" => _actionHandlers.HandleGetPinned(root),
                "get_transfers" => _actionHandlers.HandleGetTransfers(),
                "backup_network" => _actionHandlers.HandleBackupNetwork(),
                "restore_network" => _actionHandlers.HandleRestoreNetwork(root),
                "block_user" => _actionHandlers.HandleBlockUser(root),
                "unblock_user" => _actionHandlers.HandleUnblockUser(root),
                "update_network" => _actionHandlers.HandleUpdateNetwork(root),
                "get_contacts" => _actionHandlers.HandleGetContacts(root),
                "add_friend" => _actionHandlers.HandleAddFriend(root),
                "remove_friend" => _actionHandlers.HandleRemoveFriend(root),
                _ => JsonSerializer.Serialize(new { error = $"unknown action: {action}" }, _jsonOptions)
            };
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { error = ex.Message }, _jsonOptions);
        }
    }

    private void BroadcastStats()
    {
        _ = BroadcastEventAsync("stats_update", _dataProviders.GetStats());
    }

    public async ValueTask BroadcastEventAsync(string eventType, object data)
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

        var tasks = new List<Task>(snapshot.Length);
        foreach (var ws in snapshot)
        {
            if (ws.State != WebSocketState.Open) continue;
            tasks.Add(SendAsync(ws, bytes));
        }

        if (tasks.Count > 0)
            await Task.WhenAll(tasks);
    }

    private async Task SendAsync(WebSocket ws, byte[] bytes)
    {
        try
        {
            using var timeoutToken = new CancellationTokenSource(Constants.BroadcastWaitTimeoutMs);
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, timeoutToken.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send WebSocket message");
        }
    }

    private async Task ProcessMessageAsync(string message)
    {
        try
        {
            using var timeoutToken = new CancellationTokenSource(Constants.BroadcastWaitTimeoutMs);
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, timeoutToken.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to process WebSocket message");
        }
    }

    public string AuthToken => _authToken;

    private bool ValidateAuthentication(HttpListenerRequest request)
    {
        var token = request.Headers["X-Auth-Token"];
        if (string.IsNullOrEmpty(token))
            return false;

        return token == _authToken;
    }

    private string? ProcessMessage(string message, WebSocket ws)
    {
        try
        {
            var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            var action = root.GetProperty("action").GetString() ?? "";

            if (action == "authenticate")
            {
                var token = root.TryGetProperty("token", out var t) ? t.GetString() ?? "" : "";
                if (token == _authToken)
                {
                    _authenticatedClients[ws.Id.ToString()] = true;
                    return JsonSerializer.Serialize(new { ok = true, message = "Authenticated" }, _jsonOptions);
                }
                return JsonSerializer.Serialize(new { error = "Invalid token" }, _jsonOptions);
            }

            bool isWebSocketAuthenticated = _authenticatedClients.GetValueOrDefault(ws.Id.ToString(), false);
            if (!isWebSocketAuthenticated && action != "authenticate")
            {
                return JsonSerializer.Serialize(new { error = "Unauthorized. Please authenticate first." }, _jsonOptions);
            }

            return action switch
            {
                "get_status" => JsonSerializer.Serialize(_dataProviders.GetStatus(), _jsonOptions),
                "get_peers" => JsonSerializer.Serialize(_dataProviders.GetPeers(), _jsonOptions),
                "get_config" => JsonSerializer.Serialize(_dataProviders.GetConfig(), _jsonOptions),
                "get_dht" => JsonSerializer.Serialize(_dataProviders.GetDhtInfo(), _jsonOptions),
                "get_stats" => JsonSerializer.Serialize(_dataProviders.GetStats(), _jsonOptions),
                "get_networks" => JsonSerializer.Serialize(_dataProviders.GetKnownNetworks(), _jsonOptions),
                "get_settings" => JsonSerializer.Serialize(_dataProviders.GetSettings(), _jsonOptions),
                "get_dht_detail" => JsonSerializer.Serialize(_dataProviders.GetDhtDetail(), _jsonOptions),
                "get_dm_conversations" => JsonSerializer.Serialize(_dataProviders.GetDmConversations(), _jsonOptions),
                "get_invite_code" => _dataProviders.GetInviteCode(),
                "get_network_health" => JsonSerializer.Serialize(_dataProviders.GetNetworkHealth(), _jsonOptions),
                "get_unread" => JsonSerializer.Serialize(_dataProviders.GetUnread(), _jsonOptions),

                "connect" => _actionHandlers.HandleConnect(root),
                "ping" => _actionHandlers.HandlePing(root),
                "chat" => _actionHandlers.HandleChat(root),
                "share" => _actionHandlers.HandleShare(root),
                "send_file" => _actionHandlers.HandleSendFile(root),
                "disconnect" => _actionHandlers.HandleDisconnect(root),
                "save_config" => _actionHandlers.HandleSaveConfig(root),
                "join_network" => _actionHandlers.HandleJoinNetwork(root),
                "create_network" => _actionHandlers.HandleCreateNetwork(root),
                "remove_network" => _actionHandlers.HandleRemoveNetwork(root),
                "get_channels" => _actionHandlers.HandleGetChannels(root),
                "create_channel" => _actionHandlers.HandleCreateChannel(root),
                "delete_channel" => _actionHandlers.HandleDeleteChannel(root),
                "get_messages" => _actionHandlers.HandleGetMessages(root),
                "send_message" => _actionHandlers.HandleSendMessage(root),
                "generate_invite" => _actionHandlers.HandleGenerateInvite(root),
                "import_invite" => _actionHandlers.HandleImportInvite(root),
                "update_settings" => _actionHandlers.HandleUpdateSettings(root),
                "send_dm" => _actionHandlers.HandleSendDm(root),
                "get_dm" => _actionHandlers.HandleGetDm(root),
                "invite_channel" => _actionHandlers.HandleInviteChannel(root),
                "ping_peer" => _actionHandlers.HandlePingPeer(root),
                "send_file_to_peer" => _actionHandlers.HandleSendFileToPeer(root),
                "get_roles" => _actionHandlers.HandleGetRoles(root),
                "promote_admin" => _actionHandlers.HandlePromoteAdmin(root),
                "demote_admin" => _actionHandlers.HandleDemoteAdmin(root),
                "kick_member" => _actionHandlers.HandleKickMember(root),
                "edit_message" => _actionHandlers.HandleEditMessage(root),
                "delete_message" => _actionHandlers.HandleDeleteMessage(root),
                "typing_indicator" => _actionHandlers.HandleTypingIndicator(root),
                "mark_read" => _actionHandlers.HandleMarkRead(root),
                "search_messages" => _actionHandlers.HandleSearchMessages(root),
                "add_reaction" => _actionHandlers.HandleAddReaction(root),
                "remove_reaction" => _actionHandlers.HandleRemoveReaction(root),
                "pin_message" => _actionHandlers.HandlePinMessage(root),
                "unpin_message" => _actionHandlers.HandleUnpinMessage(root),
                "get_pinned" => _actionHandlers.HandleGetPinned(root),
                "get_transfers" => _actionHandlers.HandleGetTransfers(),
                "backup_network" => _actionHandlers.HandleBackupNetwork(),
                "restore_network" => _actionHandlers.HandleRestoreNetwork(root),
                "block_user" => _actionHandlers.HandleBlockUser(root),
                "unblock_user" => _actionHandlers.HandleUnblockUser(root),
                "update_network" => _actionHandlers.HandleUpdateNetwork(root),
                "get_contacts" => _actionHandlers.HandleGetContacts(root),
                "add_friend" => _actionHandlers.HandleAddFriend(root),
                "remove_friend" => _actionHandlers.HandleRemoveFriend(root),
                "authenticate" => JsonSerializerSerialize(new { error = "Authentication action not allowed here" }, _jsonOptions),
                _ => JsonSerializerSerialize(new { error = $"unknown action: {action}" }, _jsonOptions)
            };
        }
        catch (Exception ex)
        {
            return JsonSerializerSerialize(new { error = ex.Message }, _jsonOptions);
        }
    }

    private string JsonSerializerSerialize(object obj, JsonSerializerOptions options)
    {
        return JsonSerializer.Serialize(obj, options);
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
                try { ws.Dispose(); } catch (Exception ex) { _logger.LogWarning(ex, "Failed to dispose WebSocket client"); }
            }
            _clients.Clear();
        }
    }
}
