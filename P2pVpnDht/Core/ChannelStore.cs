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
    private readonly ConcurrentDictionary<string, ConcurrentBag<ChannelMessage>> _channelMessages = new();
    private readonly ConcurrentDictionary<string, ConcurrentBag<DirectMessage>> _directMessages = new();
    private readonly ConcurrentDictionary<string, int> _unreadCounts = new();
    private readonly ConcurrentDictionary<string, string> _messageToChannelIndex = new();
    private readonly ReaderWriterLockSlim _rwLock = new();
    private const int MaxMessagesPerChannel = 500;
    private const int MaxDirectMessages = 200;
    private const int MaxMessagesPerChannel = 500;
    private const int MaxDirectMessages = 200;

    public IReadOnlyList<Channel> GetChannels(string networkName)
    {
        if (!_networkChannels.TryGetValue(networkName, out var channels))
        {
            _rwLock.EnterWriteLock();
            try
            {
                if (!_networkChannels.TryGetValue(networkName, out channels))
                {
                    CreateDefaultChannels(networkName);
                    channels = _networkChannels[networkName];
                }
            }
            finally
            {
                _rwLock.ExitWriteLock();
            }
        }
        return channels;
    }

    public Channel? GetChannel(string networkName, string channelId)
    {
        var channels = GetChannels(networkName);
        for (int i = 0; i < channels.Count; i++)
        {
            var c = channels[i];
            if (c.Id == channelId || c.Name.Equals(channelId, StringComparison.OrdinalIgnoreCase))
                return c;
        }
        return null;
    }

    public Channel CreateChannel(string networkName, string name, string type = "text")
    {
        _rwLock.EnterWriteLock();
        try
        {
            if (!_networkChannels.ContainsKey(networkName))
                CreateDefaultChannels(networkName);
            var channel = new Channel { Name = name, Type = type };
            _networkChannels[networkName].Add(channel);
            _channelMessages.TryAdd(channel.Id, new ConcurrentBag<ChannelMessage>());
            return channel;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public bool DeleteChannel(string networkName, string channelId)
    {
        _rwLock.EnterWriteLock();
        try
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
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public void AddMessage(string channelId, ChannelMessage message)
    {
        var msgs = _channelMessages.GetOrAdd(channelId, _ => new ConcurrentBag<ChannelMessage>());
        msgs.Add(message);
        
        int count = 0;
        foreach (var _ in msgs) count++;
        if (count > MaxMessagesPerChannel)
        {
            _rwLock.EnterWriteLock();
            try
            {
                if (_channelMessages.TryGetValue(channelId, out var currentMsgs))
                {
                    var toKeep = currentMsgs.Take(MaxMessagesPerChannel).ToList();
                    _channelMessages[channelId] = new ConcurrentBag<ChannelMessage>(toKeep);
                }
            }
            finally
            {
                _rwLock.ExitWriteLock();
            }
        }
        
        _messageToChannelIndex[message.Id] = channelId;
        _unreadCounts.AddOrUpdate(channelId, 1, (_, count) => count + 1);
    }

    public IReadOnlyList<ChannelMessage> GetMessages(string channelId, int limit = 50)
    {
        if (!_channelMessages.TryGetValue(channelId, out var msgs))
            return Array.Empty<ChannelMessage>();
        var msgList = msgs.ToList();
        var count = Math.Min(limit, msgList.Count);
        if (count == 0) return Array.Empty<ChannelMessage>();
        var result = new ChannelMessage[count];
        var idx = 0;
        for (var i = msgList.Count - 1; i >= 0 && idx < count; i--)
        {
            if (!msgList[i].IsDeleted)
                result[idx++] = msgList[i];
        }
        if (idx < count)
        {
            var resized = new ChannelMessage[idx];
            Array.Copy(result, 0, resized, 0, idx);
            return resized;
        }
        return result;
    }

    public bool EditMessage(string channelId, string messageId, string newText)
    {
        if (!_channelMessages.TryGetValue(channelId, out var msgs)) return false;
        var msgList = msgs.ToList();
        var idx = msgList.FindIndex(m => m.Id == messageId);
        if (idx < 0) return false;
        var old = msgList[idx];
        var newMsg = new ChannelMessage
        {
            Id = old.Id, ChannelId = old.ChannelId, SenderIp = old.SenderIp,
            SenderNodeId = old.SenderNodeId, SenderName = old.SenderName,
            Text = newText, FilePath = old.FilePath, Timestamp = old.Timestamp,
            IsEdited = true, EditedAt = DateTime.UtcNow, IsPinned = old.IsPinned,
            ReplyToId = old.ReplyToId, Reactions = old.Reactions
        };
        msgList[idx] = newMsg;
        _channelMessages[channelId] = new ConcurrentBag<ChannelMessage>(msgList);
        _messageToChannelIndex[messageId] = channelId;
        return true;
    }

    public bool DeleteMessage(string channelId, string messageId)
    {
        if (!_channelMessages.TryGetValue(channelId, out var msgs)) return false;
        var msgList = msgs.ToList();
        var idx = msgList.FindIndex(m => m.Id == messageId);
        if (idx < 0) return false;
        msgList[idx].IsDeleted = true;
        _messageToChannelIndex.TryRemove(messageId, out _);
        _channelMessages[channelId] = new ConcurrentBag<ChannelMessage>(msgList);
        return true;
    }

    public bool PinMessage(string channelId, string messageId)
    {
        if (!_channelMessages.TryGetValue(channelId, out var msgs)) return false;
        var msgList = msgs.ToList();
        var idx = msgList.FindIndex(m => m.Id == messageId);
        if (idx < 0) return false;
        msgList[idx].IsPinned = true;
        _channelMessages[channelId] = new ConcurrentBag<ChannelMessage>(msgList);
        return true;
    }

    public bool UnpinMessage(string channelId, string messageId)
    {
        if (!_channelMessages.TryGetValue(channelId, out var msgs)) return false;
        var msgList = msgs.ToList();
        var idx = msgList.FindIndex(m => m.Id == messageId);
        if (idx < 0) return false;
        msgList[idx].IsPinned = false;
        _channelMessages[channelId] = new ConcurrentBag<ChannelMessage>(msgList);
        return true;
    }

    public IReadOnlyList<ChannelMessage> GetPinnedMessages(string channelId)
    {
        if (!_channelMessages.TryGetValue(channelId, out var msgs))
            return Array.Empty<ChannelMessage>();
        return msgs.Where(m => m.IsPinned && !m.IsDeleted).ToList();
    }

    public bool AddReaction(string channelId, string messageId, string emoji, string reactorIp)
    {
        if (!_channelMessages.TryGetValue(channelId, out var msgs)) return false;
        var msgList = msgs.ToList();
        var idx = msgList.FindIndex(m => m.Id == messageId);
        if (idx < 0) return false;
        var msg = msgList[idx];
        if (!msg.Reactions.ContainsKey(emoji))
            msg.Reactions[emoji] = new List<string>();
        if (!msg.Reactions[emoji].Contains(reactorIp))
            msg.Reactions[emoji].Add(reactorIp);
        msgList[idx] = msg;
        _channelMessages[channelId] = new ConcurrentBag<ChannelMessage>(msgList);
        return true;
    }

    public bool RemoveReaction(string channelId, string messageId, string emoji, string reactorIp)
    {
        if (!_channelMessages.TryGetValue(channelId, out var msgs)) return false;
        var msgList = msgs.ToList();
        var idx = msgList.FindIndex(m => m.Id == messageId);
        if (idx < 0) return false;
        var msg = msgList[idx];
        if (msg.Reactions.TryGetValue(emoji, out var reactors))
        {
            reactors.Remove(reactorIp);
            if (reactors.Count == 0)
                msg.Reactions.Remove(emoji);
        }
        msgList[idx] = msg;
        _channelMessages[channelId] = new ConcurrentBag<ChannelMessage>(msgList);
        return true;
    }

    public void AddDirectMessage(DirectMessage dm)
    {
        var key = GetDmKey(dm.SenderIp, dm.ReceiverIp);
        var msgs = _directMessages.GetOrAdd(key, _ => new ConcurrentBag<DirectMessage>());
        msgs.Add(dm);
        
        int count = 0;
        foreach (var _ in msgs) count++;
        if (count > MaxDirectMessages)
        {
            var msgList = msgs.ToList();
            msgList = msgList.Take(MaxDirectMessages).ToList();
            _directMessages[key] = new ConcurrentBag<DirectMessage>(msgList);
        }
        
        _unreadCounts.AddOrUpdate($"dm_{dm.SenderIp}", 1, (_, count) => count + 1);
    }

    public IReadOnlyList<DirectMessage> GetDirectMessages(string ip1, string ip2, int limit = 50)
    {
        var key = GetDmKey(ip1, ip2);
        if (!_directMessages.TryGetValue(key, out var msgs))
            return Array.Empty<DirectMessage>();
        var msgList = msgs.ToList();
        var count = Math.Min(limit, msgList.Count);
        if (count == 0) return Array.Empty<DirectMessage>();
        var result = new DirectMessage[count];
        var idx = 0;
        for (var i = msgList.Count - 1; i >= 0 && idx < count; i--)
        {
            result[idx++] = msgList[i];
        }
        if (idx < count)
        {
            var resized = new DirectMessage[idx];
            Array.Copy(result, 0, resized, 0, idx);
            return resized;
        }
        return result;
    }

    public IReadOnlyList<string> GetDmConversations(string myIp)
    {
        var conversations = new HashSet<string>();
        foreach (var key in _directMessages.Keys)
        {
            if (key.Contains(myIp))
            {
                var otherIp = key.Replace(myIp, "").Trim('|');
                if (!string.IsNullOrEmpty(otherIp))
                    conversations.Add(otherIp);
            }
        }
        return conversations.ToList();
    }

    private static string GetDmKey(string ip1, string ip2)
    {
        return string.Compare(ip1, ip2, StringComparison.Ordinal) < 0 ? $"{ip1}|{ip2}" : $"{ip2}|{ip1}";
    }

    private string? GetChannelIdByMessageId(string messageId)
    {
        _messageToChannelIndex.TryGetValue(messageId, out var channelId);
        return channelId;
    }

    private void CreateDefaultChannels(string networkName)
    {
        _networkChannels[networkName] = new List<Channel>
        {
            new() { Id = "general", Name = "general", Type = "text", IsDefault = true },
            new() { Id = "system-logs", Name = "system-logs", Type = "text", IsDefault = true },
        };
        foreach (var ch in _networkChannels[networkName])
            _channelMessages.TryAdd(ch.Id, new ConcurrentBag<ChannelMessage>());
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
            var channelIds = _networkChannels[networkName].Select(c => c.Id).ToHashSet();
            
            foreach (var kvp in _channelMessages)
            {
                if (!channelIds.Contains(kvp.Key)) continue;
                if (!_channelMessages.TryGetValue(kvp.Key, out var msgs)) continue;
                
                for (int i = 0; i < msgs.Count; i++)
                {
                    var m = msgs[i];
                    if (!m.IsDeleted && (m.Text.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                       m.SenderName.Contains(query, StringComparison.OrdinalIgnoreCase)))
                    {
                        results.Add(m);
                        if (results.Count >= limit) break;
                    }
                }
                if (results.Count >= limit) break;
            }
            results.Sort((a, b) => b.Timestamp.CompareTo(a.Timestamp));
            if (results.Count > limit)
                results.RemoveRange(limit, results.Count - limit);
            return results;
        }
    }
}
