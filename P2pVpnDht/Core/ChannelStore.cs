using System.Collections.Concurrent;

namespace P2pVpnDht.Core;

public sealed class Channel
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; init; } = "";
    public string Type { get; init; } = "text";
    public bool IsDefault { get; init; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
}

public sealed class ChannelMessage
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public string ChannelId { get; init; } = "";
    public string SenderIp { get; init; } = "";
    public string SenderNodeId { get; init; } = "";
    public string SenderName { get; init; } = "";
    public string Text { get; init; } = "";
    public string? FilePath { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    public bool IsEdited { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? EditedAt { get; set; }
    public bool IsPinned { get; set; }
    public string? ReplyToId { get; set; }
    public Dictionary<string, List<string>> Reactions { get; set; } = new();
}

public sealed class MessageReaction
{
    public string Emoji { get; init; } = "";
    public string ReactorIp { get; init; } = "";
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
}

public sealed class DirectMessage
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public string SenderIp { get; init; } = "";
    public string SenderNodeId { get; init; } = "";
    public string SenderName { get; init; } = "";
    public string ReceiverIp { get; init; } = "";
    public string Text { get; init; } = "";
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
}

public sealed class ChannelStore
{
    private readonly ConcurrentDictionary<string, List<Channel>> _networkChannels = new();
    private readonly ConcurrentDictionary<string, List<ChannelMessage>> _channelMessages = new();
    private readonly ConcurrentDictionary<string, List<DirectMessage>> _directMessages = new();
    private readonly ConcurrentDictionary<string, int> _unreadCounts = new();
    private readonly object _lock = new();
    private const int MaxMessagesPerChannel = 500;
    private const int MaxDirectMessages = 200;

    public IReadOnlyList<Channel> GetChannels(string networkName)
    {
        lock (_lock)
        {
            if (!_networkChannels.ContainsKey(networkName))
                CreateDefaultChannels(networkName);
            return _networkChannels[networkName].ToList();
        }
    }

    public Channel? GetChannel(string networkName, string channelId)
    {
        return GetChannels(networkName).FirstOrDefault(c => c.Id == channelId || c.Name.Equals(channelId, StringComparison.OrdinalIgnoreCase));
    }

    public Channel CreateChannel(string networkName, string name, string type = "text")
    {
        lock (_lock)
        {
            if (!_networkChannels.ContainsKey(networkName))
                CreateDefaultChannels(networkName);
            var channel = new Channel { Name = name, Type = type };
            _networkChannels[networkName].Add(channel);
            _channelMessages[channel.Id] = new List<ChannelMessage>();
            return channel;
        }
    }

    public bool DeleteChannel(string networkName, string channelId)
    {
        lock (_lock)
        {
            if (_networkChannels.TryGetValue(networkName, out var channels))
            {
                var ch = channels.FirstOrDefault(c => (c.Id == channelId || c.Name.Equals(channelId, StringComparison.OrdinalIgnoreCase)) && !c.IsDefault);
                if (ch != null)
                {
                    channels.Remove(ch);
                    _channelMessages.TryRemove(ch.Id, out _);
                    return true;
                }
            }
            return false;
        }
    }

    public void AddMessage(string channelId, ChannelMessage message)
    {
        lock (_lock)
        {
            if (!_channelMessages.ContainsKey(channelId))
                _channelMessages[channelId] = new List<ChannelMessage>();
            var msgs = _channelMessages[channelId];
            msgs.Add(message);
            if (msgs.Count > MaxMessagesPerChannel)
                msgs.RemoveAt(0);
        }
        _unreadCounts.AddOrUpdate(channelId, 1, (_, count) => count + 1);
    }

    public IReadOnlyList<ChannelMessage> GetMessages(string channelId, int limit = 50)
    {
        lock (_lock)
        {
            if (!_channelMessages.TryGetValue(channelId, out var msgs))
                return Array.Empty<ChannelMessage>();
            return msgs.Where(m => !m.IsDeleted).TakeLast(limit).ToList();
        }
    }

    public bool EditMessage(string channelId, string messageId, string newText)
    {
        lock (_lock)
        {
            if (!_channelMessages.TryGetValue(channelId, out var msgs)) return false;
            var idx = msgs.FindIndex(m => m.Id == messageId);
            if (idx < 0) return false;
            var old = msgs[idx];
            msgs[idx] = new ChannelMessage
            {
                Id = old.Id, ChannelId = old.ChannelId, SenderIp = old.SenderIp,
                SenderNodeId = old.SenderNodeId, SenderName = old.SenderName,
                Text = newText, FilePath = old.FilePath, Timestamp = old.Timestamp,
                IsEdited = true, EditedAt = DateTime.UtcNow, IsPinned = old.IsPinned,
                ReplyToId = old.ReplyToId, Reactions = old.Reactions
            };
            return true;
        }
    }

    public bool DeleteMessage(string channelId, string messageId)
    {
        lock (_lock)
        {
            if (!_channelMessages.TryGetValue(channelId, out var msgs)) return false;
            var msg = msgs.FirstOrDefault(m => m.Id == messageId);
            if (msg == null) return false;
            msg.IsDeleted = true;
            return true;
        }
    }

    public bool PinMessage(string channelId, string messageId)
    {
        lock (_lock)
        {
            if (!_channelMessages.TryGetValue(channelId, out var msgs)) return false;
            var msg = msgs.FirstOrDefault(m => m.Id == messageId);
            if (msg == null) return false;
            msg.IsPinned = true;
            return true;
        }
    }

    public bool UnpinMessage(string channelId, string messageId)
    {
        lock (_lock)
        {
            if (!_channelMessages.TryGetValue(channelId, out var msgs)) return false;
            var msg = msgs.FirstOrDefault(m => m.Id == messageId);
            if (msg == null) return false;
            msg.IsPinned = false;
            return true;
        }
    }

    public IReadOnlyList<ChannelMessage> GetPinnedMessages(string channelId)
    {
        lock (_lock)
        {
            if (!_channelMessages.TryGetValue(channelId, out var msgs))
                return Array.Empty<ChannelMessage>();
            return msgs.Where(m => m.IsPinned && !m.IsDeleted).ToList();
        }
    }

    public bool AddReaction(string channelId, string messageId, string emoji, string reactorIp)
    {
        lock (_lock)
        {
            if (!_channelMessages.TryGetValue(channelId, out var msgs)) return false;
            var msg = msgs.FirstOrDefault(m => m.Id == messageId);
            if (msg == null) return false;
            if (!msg.Reactions.ContainsKey(emoji))
                msg.Reactions[emoji] = new List<string>();
            if (!msg.Reactions[emoji].Contains(reactorIp))
                msg.Reactions[emoji].Add(reactorIp);
            return true;
        }
    }

    public bool RemoveReaction(string channelId, string messageId, string emoji, string reactorIp)
    {
        lock (_lock)
        {
            if (!_channelMessages.TryGetValue(channelId, out var msgs)) return false;
            var msg = msgs.FirstOrDefault(m => m.Id == messageId);
            if (msg == null) return false;
            if (msg.Reactions.TryGetValue(emoji, out var reactors))
            {
                reactors.Remove(reactorIp);
                if (reactors.Count == 0)
                    msg.Reactions.Remove(emoji);
            }
            return true;
        }
    }

    public void AddDirectMessage(DirectMessage dm)
    {
        var key = GetDmKey(dm.SenderIp, dm.ReceiverIp);
        lock (_lock)
        {
            if (!_directMessages.ContainsKey(key))
                _directMessages[key] = new List<DirectMessage>();
            var msgs = _directMessages[key];
            msgs.Add(dm);
            if (msgs.Count > MaxDirectMessages)
                msgs.RemoveAt(0);
        }
        _unreadCounts.AddOrUpdate($"dm_{dm.SenderIp}", 1, (_, count) => count + 1);
    }

    public IReadOnlyList<DirectMessage> GetDirectMessages(string ip1, string ip2, int limit = 50)
    {
        var key = GetDmKey(ip1, ip2);
        lock (_lock)
        {
            if (!_directMessages.TryGetValue(key, out var msgs))
                return Array.Empty<DirectMessage>();
            return msgs.TakeLast(limit).ToList();
        }
    }

    public IReadOnlyList<string> GetDmConversations(string myIp)
    {
        lock (_lock)
        {
            return _directMessages.Keys
                .Where(k => k.Contains(myIp))
                .Select(k => k.Replace(myIp, "").Trim('|'))
                .Where(ip => !string.IsNullOrEmpty(ip))
                .Distinct().ToList();
        }
    }

    private static string GetDmKey(string ip1, string ip2)
    {
        return string.Compare(ip1, ip2, StringComparison.Ordinal) < 0 ? $"{ip1}|{ip2}" : $"{ip2}|{ip1}";
    }

    private void CreateDefaultChannels(string networkName)
    {
        _networkChannels[networkName] = new List<Channel>
        {
            new() { Id = "general", Name = "general", Type = "text", IsDefault = true },
            new() { Id = "system-logs", Name = "system-logs", Type = "text", IsDefault = true },
        };
        foreach (var ch in _networkChannels[networkName])
            _channelMessages[ch.Id] = new List<ChannelMessage>();
    }

    public void IncrementUnread(string channelId, string excludeSenderIp)
    {
        _unreadCounts.AddOrUpdate(channelId, 1, (_, count) => count + 1);
    }

    public int GetUnreadCount(string channelId)
    {
        return _unreadCounts.TryGetValue(channelId, out var count) ? count : 0;
    }

    public void MarkAsRead(string channelId)
    {
        _unreadCounts.TryRemove(channelId, out _);
    }

    public IReadOnlyDictionary<string, int> GetAllUnread()
    {
        return _unreadCounts.ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    public void IncrementDmUnread(string otherIp)
    {
        _unreadCounts.AddOrUpdate($"dm_{otherIp}", 1, (_, count) => count + 1);
    }

    public int GetDmUnread(string otherIp)
    {
        return _unreadCounts.TryGetValue($"dm_{otherIp}", out var count) ? count : 0;
    }

    public void MarkDmAsRead(string otherIp)
    {
        _unreadCounts.TryRemove($"dm_{otherIp}", out _);
    }

    public List<ChannelMessage> SearchMessages(string networkName, string query, int limit = 50)
    {
        lock (_lock)
        {
            var results = new List<ChannelMessage>();
            if (!_networkChannels.ContainsKey(networkName)) return results;
            foreach (var ch in _networkChannels[networkName])
            {
                if (_channelMessages.TryGetValue(ch.Id, out var msgs))
                {
                    var matches = msgs.Where(m => !m.IsDeleted &&
                        (m.Text.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                         m.SenderName.Contains(query, StringComparison.OrdinalIgnoreCase)));
                    results.AddRange(matches);
                }
            }
            return results.OrderByDescending(m => m.Timestamp).Take(limit).ToList();
        }
    }
}
