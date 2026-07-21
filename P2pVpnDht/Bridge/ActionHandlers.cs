using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;
using P2pVpnDht.Bridge;

namespace P2pVpnDht.Bridge;

public sealed class ActionHandlers
{
    private readonly Node _node;
    private readonly ILogger _logger;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly ConcurrentDictionary<string, string> _staticJsonCache;
    private readonly Func<string, object, ValueTask> _broadcastEventAsync;
    private readonly DataProviders _dataProviders;

    public ActionHandlers(Node node, ILogger logger, JsonSerializerOptions jsonOptions,
        ConcurrentDictionary<string, string> staticJsonCache,
        Func<string, object, ValueTask> broadcastEventAsync,
        DataProviders dataProviders)
    {
        _node = node;
        _logger = logger;
        _jsonOptions = jsonOptions;
        _staticJsonCache = staticJsonCache;
        _broadcastEventAsync = broadcastEventAsync;
        _dataProviders = dataProviders;
    }

    private string GetCachedOrSerialize(string key, object obj)
    {
        if (_staticJsonCache.TryGetValue(key, out var cached))
            return cached;
        return JsonSerializer.Serialize(obj, _jsonOptions);
    }

    public string HandleConnect(JsonElement root)
    {
        var address = root.GetProperty("address").GetString() ?? "";
        _ = Task.Run(async () =>
        {
            try
            {
                var parts = address.Split(':');
                if (parts.Length == 2 && 
                    IPAddress.TryParse(parts[0], out var ipAddress) && 
                    int.TryParse(parts[1], out var port))
                {
                    var ep = new IPEndPoint(ipAddress, port);
                    await _node.Dht.BootstrapAsync(ep, CancellationToken.None);
                }
                else
                {
                    _logger.LogWarning("Invalid endpoint format: {Endpoint}", address);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Connect error");
            }
        });
        return JsonSerializer.Serialize(new { ok = true, message = $"Connecting to {address}" }, _jsonOptions);
    }

    public string HandlePing(JsonElement root)
    {
        var ip = root.GetProperty("ip").GetString() ?? "";
        _ = _node.SendDataAsync(ip, new byte[28]);
        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    public string HandleChat(JsonElement root)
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

    public string HandleShare(JsonElement root)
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

    public string HandleSendFile(JsonElement root)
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

    public string HandleDisconnect(JsonElement root)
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

    public string HandleSaveConfig(JsonElement root)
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

    public string HandleJoinNetwork(JsonElement root)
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

    public string HandleCreateNetwork(JsonElement root)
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

    public string HandleRemoveNetwork(JsonElement root)
    {
        var name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(name))
            return GetCachedOrSerialize("name_required", new { error = "name required" });

        _node.NetworkStore.Remove(name);
        _logger.LogInformation("Removed network: {Network}", name);
        return JsonSerializer.Serialize(new { ok = true, name }, _jsonOptions);
    }

    public string HandleGetChannels(JsonElement root)
    {
        var network = root.TryGetProperty("network", out var n) ? n.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        var channels = _node.ChannelStore.GetChannels(network);
        return JsonSerializer.Serialize(new { channels = channels.Select(c => new { c.Id, c.Name, c.Type, c.CreatedAt }) }, _jsonOptions);
    }

    public string HandleCreateChannel(JsonElement root)
    {
        var name = root.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
        var type = root.TryGetProperty("type", out var tEl) ? tEl.GetString() ?? "text" : "text";
        var network = root.TryGetProperty("network", out var netEl) ? netEl.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        if (string.IsNullOrEmpty(name)) return _staticJsonCache["name_required"];
        var ch = _node.ChannelStore.CreateChannel(network, name, type);
        _ = _broadcastEventAsync("channel_created", new { ch.Id, ch.Name, ch.Type, network });
        return JsonSerializer.Serialize(new { ok = true, ch.Id, ch.Name, ch.Type }, _jsonOptions);
    }

    public string HandleDeleteChannel(JsonElement root)
    {
        var network = root.TryGetProperty("network", out var nEl) ? nEl.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(channelId)) return _staticJsonCache["name_required"];
        var ok = _node.ChannelStore.DeleteChannel(network, channelId);
        if (ok) _ = _broadcastEventAsync("channel_deleted", new { channelId, network });
        return JsonSerializer.Serialize(new { ok }, _jsonOptions);
    }

    public string HandleGetMessages(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() : null;
        if (channelId == null) channelId = root.TryGetProperty("channel", out var chEl) ? chEl.GetString() ?? "general" : "general";
        var limit = root.TryGetProperty("limit", out var lEl) ? lEl.GetInt32() : 50;
        var messages = _node.ChannelStore.GetMessages(channelId, limit);
        _node.ChannelStore.MarkAsRead(channelId);
        return JsonSerializer.Serialize(new { messages = messages.Select(m => new { m.Id, channel = m.ChannelId, m.SenderIp, m.SenderName, m.Text, m.Timestamp, m.IsEdited, m.IsPinned, m.ReplyToId, Reactions = m.Reactions }) }, _jsonOptions);
    }

    public string HandleSendMessage(JsonElement root)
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

        _ = _broadcastEventAsync("channel_message", new { msg.Id, msg.ChannelId, msg.SenderIp, msg.SenderName, msg.Text, msg.Timestamp });
        return JsonSerializer.Serialize(new { ok = true, msg.Id }, _jsonOptions);
    }

    public string HandleGenerateInvite(JsonElement root)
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

    public string HandleImportInvite(JsonElement root)
    {
        var code = root.TryGetProperty("code", out var cEl) ? cEl.GetString() ?? "" : "";
        var filePath = root.TryGetProperty("path", out var pEl) ? pEl.GetString() ?? "" : "";

        if (!string.IsNullOrEmpty(filePath))
        {
<<<<<<< HEAD
            string sanitizedPath = InputSanitizer.SanitizeFilePath(filePath);
            var data = InviteFile.LoadFromFile(sanitizedPath);
            if (data == null) return _staticJsonCache["no_path"];
            var parsed = InviteFile.Parse(data);
            if (parsed == null) return JsonSerializer.Serialize(new { error = "Invalid or corrupted invite file" }, _jsonOptions);
            _ = Task.Run(async () =>
=======
            try
>>>>>>> buttery-gas-origin/buttery-gas
            {
                string sanitizedPath = InputSanitizer.SanitizeFilePath(filePath);
                var data = InviteFile.LoadFromFile(sanitizedPath);
                if (data == null) return _staticJsonCache["no_path"];
                var parsed = InviteFile.Parse(data);
                if (parsed == null) return JsonSerializer.Serialize(new { error = "Invalid or corrupted invite file" }, _jsonOptions);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        _node.NetworkStore.Add(parsed.Value.Network);
                        var parts = parsed.Value.Endpoint.Split(':');
                        if (parts.Length == 2 && 
                            IPAddress.TryParse(parts[0], out var ipAddress) && 
                            int.TryParse(parts[1], out var port))
                        {
                            var ep = new IPEndPoint(ipAddress, port);
                            await _node.Dht.BootstrapAsync(ep, CancellationToken.None);
                        }
                        else
                        {
                            _logger.LogWarning("Invalid endpoint format: {Endpoint}", parsed.Value.Endpoint);
                        }
                    }
                    catch (Exception ex) { _logger.LogError(ex, "Failed to import invite from file: {FilePath}", sanitizedPath); }
                });
                return JsonSerializer.Serialize(new { ok = true, parsed.Value.Network, parsed.Value.Endpoint }, _jsonOptions);
            }
            catch (Exception ex)
            {
                return JsonSerializer.Serialize(new { error = "Invalid file path: " + ex.Message }, _jsonOptions);
            }
        }

        if (!string.IsNullOrEmpty(code))
        {
            var cleanCode = code.Trim();
            if (cleanCode.StartsWith("P2PVPN:"))
                cleanCode = cleanCode[7..];

            string? network = null;
            string endpoint;

            var parts = cleanCode.Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 3)
            {
                network = InputSanitizer.SanitizeNetworkName(parts[0]);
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
                    if (epParts.Length == 2 && 
                        IPAddress.TryParse(epParts[0], out var ipAddress) && 
                        int.TryParse(epParts[1], out var port))
                    {
                        var ep = new IPEndPoint(ipAddress, port);
                        _logger.LogInformation("Connecting to invite endpoint: {Endpoint}", ep);
                        await _node.Dht.BootstrapAsync(ep, CancellationToken.None);
                    }
                    else
                    {
                        _logger.LogWarning("Invalid endpoint format: {Endpoint}", endpoint);
                    }
                }
                catch (Exception ex) { _logger.LogError(ex, "Failed to import invite code: {Code}", code); }
            });
            return JsonSerializer.Serialize(new { ok = true, network, endpoint }, _jsonOptions);
        }

        return JsonSerializer.Serialize(new { error = "Provide code or path" }, _jsonOptions);
    }

    public string HandleUpdateSettings(JsonElement root)
    {
        var name = root.TryGetProperty("displayName", out var dn) ? dn.GetString() : null;
        if (name == null) name = root.TryGetProperty("username", out var un) ? un.GetString() : null;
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

    public string HandleSendDm(JsonElement root)
    {
        var targetIp = root.TryGetProperty("targetIp", out var tEl) ? tEl.GetString() : null;
        if (targetIp == null) targetIp = root.TryGetProperty("peerId", out var pEl) ? pEl.GetString() ?? "" : "";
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

        _ = _broadcastEventAsync("dm_message", new { dm.Id, dm.SenderIp, dm.SenderName, dm.ReceiverIp, dm.Text, dm.Timestamp });
        return JsonSerializer.Serialize(new { ok = true, dm.Id }, _jsonOptions);
    }

    public string HandleGetDm(JsonElement root)
    {
        var otherIp = root.TryGetProperty("otherIp", out var oEl) ? oEl.GetString() : null;
        if (otherIp == null) otherIp = root.TryGetProperty("peerId", out var pEl) ? pEl.GetString() ?? "" : "";
        var limit = root.TryGetProperty("limit", out var lEl) ? lEl.GetInt32() : 50;
        if (string.IsNullOrEmpty(otherIp))
            return JsonSerializer.Serialize(new { error = "otherIp required" }, _jsonOptions);

        var messages = _node.ChannelStore.GetDirectMessages(_node.VirtualIp, otherIp, limit);
        _node.ChannelStore.MarkDmAsRead(otherIp);
        var dmChannel = $"dm-{otherIp}";
        return JsonSerializer.Serialize(new { messages = messages.Select(m => new { m.Id, channel = dmChannel, sender = m.SenderIp, senderName = m.SenderName, text = m.Text, timestamp = m.Timestamp, isDM = true }) }, _jsonOptions);
    }

    public string HandleInviteChannel(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "general" : "general";
        var network = root.TryGetProperty("network", out var nEl) ? nEl.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        var channel = _node.ChannelStore.GetChannel(network, channelId);
        if (channel == null) return JsonSerializer.Serialize(new { error = "Channel not found" }, _jsonOptions);
        var code = InviteFile.GenerateShareCode($"{network}/#{channel.Name}", _node.ExternalEndpoint?.ToString() ?? $"127.0.0.1:{_node.Config.UdpPort}");
        return JsonSerializer.Serialize(new { ok = true, code, channel = channel.Name, network }, _jsonOptions);
    }

    public string HandlePingPeer(JsonElement root)
    {
        var ip = root.TryGetProperty("ip", out var ipEl) ? ipEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(ip)) return _staticJsonCache["ip_required"];
        _ = _node.SendDataAsync(ip, new byte[Constants.PingPayloadSize]);
        return JsonSerializer.Serialize(new { ok = true, ip }, _jsonOptions);
    }

    public string HandleSendFileToPeer(JsonElement root)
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

    public string HandleGetRoles(JsonElement root)
    {
        var network = root.TryGetProperty("network", out var nEl) ? nEl.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        var roles = _node.RoleStore.GetNetworkRoles(network);
        return JsonSerializer.Serialize(new { roles = roles.Select(r => new { r.Key, Role = r.Value.ToString() }) }, _jsonOptions);
    }

    public string HandlePromoteAdmin(JsonElement root)
    {
        var nodeId = root.TryGetProperty("nodeId", out var nEl) ? nEl.GetString() ?? "" : "";
        var network = root.TryGetProperty("network", out var netEl) ? netEl.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        if (string.IsNullOrEmpty(nodeId)) return _staticJsonCache["name_required"];
        if (!_node.RoleStore.CanPromoteMember(network, _node.NodeIdHex, nodeId))
            return JsonSerializer.Serialize(new { error = "Insufficient permissions" }, _jsonOptions);
        _node.RoleStore.SetRole(network, nodeId, NetworkRole.Admin);
        _ = _broadcastEventAsync("role_changed", new { network, nodeId, role = "Admin" });
        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    public string HandleDemoteAdmin(JsonElement root)
    {
        var nodeId = root.TryGetProperty("nodeId", out var nEl) ? nEl.GetString() ?? "" : "";
        var network = root.TryGetProperty("network", out var netEl) ? netEl.GetString() ?? _node.Config.NetworkName : _node.Config.NetworkName;
        if (string.IsNullOrEmpty(nodeId)) return _staticJsonCache["name_required"];
        if (!_node.RoleStore.CanDemoteMember(network, _node.NodeIdHex, nodeId))
            return JsonSerializer.Serialize(new { error = "Insufficient permissions" }, _jsonOptions);
        _node.RoleStore.SetRole(network, nodeId, NetworkRole.Member);
        _ = _broadcastEventAsync("role_changed", new { network, nodeId, role = "Member" });
        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    public string HandleKickMember(JsonElement root)
    {
        var ip = root.TryGetProperty("ip", out var ipEl) ? ipEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(ip)) return _staticJsonCache["ip_required"];
        _ = _node.DisconnectPeerAsync(ip);
        _ = _broadcastEventAsync("member_kicked", new { ip });
        return JsonSerializer.Serialize(new { ok = true, ip }, _jsonOptions);
    }

    public string HandleEditMessage(JsonElement root)
    {
        var messageId = root.TryGetProperty("messageId", out var mEl) ? mEl.GetString() ?? "" : "";
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        var text = root.TryGetProperty("text", out var tEl) ? tEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(messageId) || string.IsNullOrEmpty(channelId) || string.IsNullOrEmpty(text))
            return JsonSerializer.Serialize(new { error = "messageId, channelId, and text required" }, _jsonOptions);
        _node.ChannelStore.EditMessage(channelId, messageId, text);
        _ = _broadcastEventAsync("message_edited", new { messageId, channelId, text });
        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    public string HandleDeleteMessage(JsonElement root)
    {
        var messageId = root.TryGetProperty("messageId", out var mEl) ? mEl.GetString() ?? "" : "";
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(messageId) || string.IsNullOrEmpty(channelId))
            return JsonSerializer.Serialize(new { error = "messageId and channelId required" }, _jsonOptions);
        _node.ChannelStore.DeleteMessage(channelId, messageId);
        _ = _broadcastEventAsync("message_deleted", new { messageId, channelId });
        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    public string HandleTypingIndicator(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        _node.Chat?.HandleTypingIndicator(_node.VirtualIp, channelId);
        _ = _broadcastEventAsync("typing", new { ip = _node.VirtualIp, name = _node.ContactStore.MyProfile.DisplayName, channelId });
        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    public string HandleMarkRead(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        var dmWith = root.TryGetProperty("dmWith", out var dEl) ? dEl.GetString() : null;
        if (!string.IsNullOrEmpty(channelId))
            _node.ChannelStore.MarkAsRead(channelId);
        else if (dmWith != null)
            _node.ChannelStore.MarkDmAsRead(dmWith);
        return JsonSerializer.Serialize(new { ok = true }, _jsonOptions);
    }

    public string HandleSearchMessages(JsonElement root)
    {
        var query = root.TryGetProperty("query", out var qEl) ? qEl.GetString() ?? "" : "";
        var limit = root.TryGetProperty("limit", out var lEl) ? lEl.GetInt32() : 50;
        if (string.IsNullOrEmpty(query) || query.Length < 2)
            return JsonSerializer.Serialize(new { messages = Array.Empty<object>() }, _jsonOptions);

        var messages = _node.ChannelStore.SearchMessages(_node.Config.NetworkName, query, limit);
        return JsonSerializer.Serialize(new { messages = messages.Select(m => new { m.Id, channel = m.ChannelId, m.SenderIp, m.SenderName, m.Text, m.Timestamp }) }, _jsonOptions);
    }

    public string HandleAddReaction(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        var messageId = root.TryGetProperty("messageId", out var mEl) ? mEl.GetString() ?? "" : "";
        var emoji = root.TryGetProperty("emoji", out var eEl) ? eEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(channelId) || string.IsNullOrEmpty(messageId) || string.IsNullOrEmpty(emoji))
            return JsonSerializer.Serialize(new { error = "channelId, messageId, and emoji required" }, _jsonOptions);
        var ok = _node.ChannelStore.AddReaction(channelId, messageId, emoji, _node.VirtualIp);
        if (ok) _ = _broadcastEventAsync("reaction_added", new { channelId, messageId, emoji, ip = _node.VirtualIp });
        return JsonSerializer.Serialize(new { ok }, _jsonOptions);
    }

    public string HandleRemoveReaction(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        var messageId = root.TryGetProperty("messageId", out var mEl) ? mEl.GetString() ?? "" : "";
        var emoji = root.TryGetProperty("emoji", out var eEl) ? eEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(channelId) || string.IsNullOrEmpty(messageId) || string.IsNullOrEmpty(emoji))
            return JsonSerializer.Serialize(new { error = "channelId, messageId, and emoji required" }, _jsonOptions);
        var ok = _node.ChannelStore.RemoveReaction(channelId, messageId, emoji, _node.VirtualIp);
        if (ok) _ = _broadcastEventAsync("reaction_removed", new { channelId, messageId, emoji, ip = _node.VirtualIp });
        return JsonSerializer.Serialize(new { ok }, _jsonOptions);
    }

    public string HandlePinMessage(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        var messageId = root.TryGetProperty("messageId", out var mEl) ? mEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(channelId) || string.IsNullOrEmpty(messageId))
            return JsonSerializer.Serialize(new { error = "channelId and messageId required" }, _jsonOptions);
        var ok = _node.ChannelStore.PinMessage(channelId, messageId);
        return JsonSerializer.Serialize(new { ok }, _jsonOptions);
    }

    public string HandleUnpinMessage(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "" : "";
        var messageId = root.TryGetProperty("messageId", out var mEl) ? mEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(channelId) || string.IsNullOrEmpty(messageId))
            return JsonSerializer.Serialize(new { error = "channelId and messageId required" }, _jsonOptions);
        var ok = _node.ChannelStore.UnpinMessage(channelId, messageId);
        return JsonSerializer.Serialize(new { ok }, _jsonOptions);
    }

    public string HandleGetPinned(JsonElement root)
    {
        var channelId = root.TryGetProperty("channelId", out var cEl) ? cEl.GetString() ?? "general" : "general";
        var messages = _node.ChannelStore.GetPinnedMessages(channelId);
        return JsonSerializer.Serialize(new { messages = messages.Select(m => new { m.Id, channel = m.ChannelId, m.SenderIp, m.SenderName, m.Text, m.Timestamp, Reactions = m.Reactions }) }, _jsonOptions);
    }

    public string HandleGetTransfers()
    {
        if (_node.FileShare == null)
            return JsonSerializer.Serialize(new { transfers = Array.Empty<object>() }, _jsonOptions);
        var transfers = _node.FileShare.ActiveTransfers.Select(t => new
        {
            t.Id, t.FileName, t.FileSize, t.BytesTransferred, t.Progress, Status = t.Status.ToString(), t.TargetIp
        }).ToList();
        return JsonSerializer.Serialize(new { transfers }, _jsonOptions);
    }

    public string HandleBackupNetwork()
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
            settings = _dataProviders.GetSettings()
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

    public string HandleRestoreNetwork(JsonElement root)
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

    public string HandleBlockUser(JsonElement root)
    {
        var nodeId = root.TryGetProperty("nodeId", out var nEl) ? nEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(nodeId)) return _staticJsonCache["name_required"];
        _node.ContactStore.GetOrCreateContact(nodeId, "");
        _node.ContactStore.ToggleBlock(nodeId);
        return JsonSerializer.Serialize(new { ok = true, blocked = _node.ContactStore.IsBlocked(nodeId) }, _jsonOptions);
    }

    public string HandleUnblockUser(JsonElement root)
    {
        var nodeId = root.TryGetProperty("nodeId", out var nEl) ? nEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(nodeId)) return _staticJsonCache["name_required"];
        if (_node.ContactStore.IsBlocked(nodeId))
            _node.ContactStore.ToggleBlock(nodeId);
        return JsonSerializer.Serialize(new { ok = true, blocked = false }, _jsonOptions);
    }

    public string HandleUpdateNetwork(JsonElement root)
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

    public string HandleGetContacts(JsonElement root)
    {
        var contacts = _node.ContactStore.GetContacts()
            .Select(c => new
            {
                nodeId = c.NodeId,
                virtualIp = c.VirtualIp,
                displayName = c.DisplayName,
                avatarColor = c.AvatarColor,
                isFriend = c.IsFriend,
                isBlocked = c.IsBlocked,
                lastSeen = c.LastSeen
            }).ToList();
        return JsonSerializer.Serialize(new { contacts }, _jsonOptions);
    }

    public string HandleAddFriend(JsonElement root)
    {
        var nodeId = root.TryGetProperty("nodeId", out var nEl) ? nEl.GetString() ?? "" : "";
        var virtualIp = root.TryGetProperty("virtualIp", out var vEl) ? vEl.GetString() ?? "" : "";
        var displayName = root.TryGetProperty("displayName", out var dEl) ? dEl.GetString() : null;
        if (string.IsNullOrEmpty(nodeId)) return _staticJsonCache["name_required"];

        var contact = _node.ContactStore.GetOrCreateContact(nodeId, virtualIp, displayName);
        if (!contact.IsFriend)
            _node.ContactStore.ToggleFriend(nodeId);

        _ = _broadcastEventAsync("friend_added", new { peerId = nodeId, peerName = contact.DisplayName, virtualIp = contact.VirtualIp });
        return JsonSerializer.Serialize(new { ok = true, nodeId }, _jsonOptions);
    }

    public string HandleRemoveFriend(JsonElement root)
    {
        var nodeId = root.TryGetProperty("nodeId", out var nEl) ? nEl.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(nodeId)) return _staticJsonCache["name_required"];

        var contact = _node.ContactStore.GetOrCreateContact(nodeId, "");
        if (contact.IsFriend)
            _node.ContactStore.ToggleFriend(nodeId);

        _ = _broadcastEventAsync("friend_removed", new { peerId = nodeId });
        return JsonSerializer.Serialize(new { ok = true, nodeId }, _jsonOptions);
    }
}
