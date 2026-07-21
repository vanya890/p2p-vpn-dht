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
    public string Text { get; set; } = "";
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

            var channel = new Channel
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Name = name,
                Type = type,
                IsDefault = false,
                CreatedAt = DateTime.UtcNow
            };

            _networkChannels.GetOrAdd(networkName, _ => new List<Channel>()).Add(channel);
            _channelMessages.GetOrAdd(channel.Id, _ => new ConcurrentBag<ChannelMessage>());
            return channel;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public void DeleteChannel(string networkName, string channelId)
    {
        _rwLock.EnterWriteLock();
        try
        {
            if (!_networkChannels.TryGetValue(networkName, out var channels))
                return;

            var channel = channels.FirstOrDefault(c => c.Id == channelId);
            if (channel != null && !channel.IsDefault)
            {
                channels.Remove(channel);
                if (channels.Count == 0)
                    _networkChannels.TryRemove(networkName, out _);
                _channelMessages.TryRemove(channelId, out _);
                _messageToChannelIndex.TryRemove(channelId, out _);
            }
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public Channel? CreateDmChannel(string networkName, string otherIp)
    {
        var channels = GetChannels(networkName);
        var dmChannel = channels.FirstOrDefault(c => c.Id.StartsWith("dm_") && c.Id.EndsWith($"_{otherIp}"));
        if (dmChannel != null)
            return dmChannel;

        _rwLock.EnterWriteLock();
        try
        {
            channels = GetChannels(networkName);
            dmChannel = channels.FirstOrDefault(c => c.Id.StartsWith("dm_") && c.Id.EndsWith($"_{otherIp}"));
            if (dmChannel != null)
                return dmChannel;

            var channelId = $"dm_{Guid.NewGuid().ToString("N")[..8]}_{otherIp}";
            var newDmChannel = new Channel
            {
                Id = channelId,
                Name = $"DM with {otherIp}",
                Type = "dm",
                IsDefault = false,
                CreatedAt = DateTime.UtcNow
            };

            _networkChannels.GetOrAdd(networkName, _ => new List<Channel>()).Add(newDmChannel);
            _channelMessages.GetOrAdd(channelId, _ => new ConcurrentBag<ChannelMessage>());
            return newDmChannel;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public IReadOnlyList<ChannelMessage> GetChannelMessages(string channelId, int limit = 50, string? before = null, string? after = null)
    {
        if (!_channelMessages.TryGetValue(channelId, out var messages))
            return new List<ChannelMessage>();

        var list = messages.ToList();
        list.Sort((a, b) => b.Timestamp.CompareTo(a.Timestamp));

        if (before != null && DateTime.TryParse(before, out var beforeTime))
            list = list.Where(m => m.Timestamp > beforeTime).ToList();
        if (after != null && DateTime.TryParse(after, out var afterTime))
            list = list.Where(m => m.Timestamp < afterTime).ToList();

        return list.Take(limit).ToList();
    }

    public ChannelMessagesResult GetPaginatedMessages(string channelId, int limit = 20, string? before = null, string? after = null)
    {
        if (!_channelMessages.TryGetValue(channelId, out var messages))
            return new ChannelMessagesResult(new List<ChannelMessage>(), false, false, null, null);

        var list = messages.ToList();
        list.Sort((a, b) => b.Timestamp.CompareTo(a.Timestamp));

        string? firstCursor = null;
        string? lastCursor = null;

        if (list.Count > 0)
        {
            firstCursor = list.First().Timestamp.ToString("o");
            lastCursor = list.Last().Timestamp.ToString("o");
        }

        if (before != null && DateTime.TryParse(before, out var beforeTime))
            list = list.Where(m => m.Timestamp > beforeTime).ToList();
        if (after != null && DateTime.TryParse(after, out var afterTime))
            list = list.Where(m => m.Timestamp < afterTime).ToList();

        bool hasPrevious = false;
        bool hasNext = false;

        if (list.Count > limit)
        {
            hasNext = true;
            list.RemoveRange(limit - 1, list.Count - (limit - 1));
        }

        if (list.Count > 0)
        {
            firstCursor = list.First().Timestamp.ToString("o");
            lastCursor = list.Last().Timestamp.ToString("o");
        }

        if (hasNext || list.Count == limit)
            hasPrevious = true;

        return new ChannelMessagesResult(list, hasPrevious, hasNext, firstCursor, lastCursor);
    }

    public ChannelMessage? GetMessage(string channelId, string messageId)
    {
        if (!_channelMessages.TryGetValue(channelId, out var messages))
            return null;

        return messages.FirstOrDefault(m => m.Id == messageId);
    }

    public ChannelMessage AddMessage(string channelId, string senderIp, string senderNodeId, string senderName, string text, string? filePath = null)
    {
        _rwLock.EnterWriteLock();
        try
        {
            var channelMsgs = _channelMessages.GetOrAdd(channelId, _ => new ConcurrentBag<ChannelMessage>());

            var message = new ChannelMessage
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                ChannelId = channelId,
                SenderIp = senderIp,
                SenderNodeId = senderNodeId,
                SenderName = senderName,
                Text = text,
                FilePath = filePath,
                Timestamp = DateTime.UtcNow,
                IsEdited = false,
                IsDeleted = false
            };

            channelMsgs.Add(message);
            _messageToChannelIndex[message.Id] = channelId;

            while (channelMsgs.Count > MaxMessagesPerChannel)
            {
                if (channelMsgs.TryTake(out var oldest))
                {
                    _messageToChannelIndex.TryRemove(oldest.Id, out _);
                }
            }

            return message;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public void EditMessage(string channelId, string messageId, string newText)
    {
        _rwLock.EnterWriteLock();
        try
        {
            if (!_channelMessages.TryGetValue(channelId, out var messages))
                return;

            var msg = messages.FirstOrDefault(m => m.Id == messageId);
            if (msg != null)
            {
                msg.IsEdited = true;
                msg.EditedAt = DateTime.UtcNow;
            }
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public void DeleteMessage(string channelId, string messageId)
    {
        _rwLock.EnterWriteLock();
        try
        {
            if (!_channelMessages.TryGetValue(channelId, out var messages))
                return;

            var msg = messages.FirstOrDefault(m => m.Id == messageId);
            if (msg != null)
            {
                msg.IsDeleted = true;
            }
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public void PinMessage(string channelId, string messageId)
    {
        _rwLock.EnterWriteLock();
        try
        {
            if (!_channelMessages.TryGetValue(channelId, out var messages))
                return;

            var msg = messages.FirstOrDefault(m => m.Id == messageId);
            if (msg != null)
                msg.IsPinned = true;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public void UnpinMessage(string channelId, string messageId)
    {
        _rwLock.EnterWriteLock();
        try
        {
            if (!_channelMessages.TryGetValue(channelId, out var messages))
                return;

            var msg = messages.FirstOrDefault(m => m.Id == messageId);
            if (msg != null)
                msg.IsPinned = false;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public IReadOnlyList<ChannelMessage> GetPinnedMessages(string channelId)
    {
        if (!_channelMessages.TryGetValue(channelId, out var messages))
            return new List<ChannelMessage>();

        return messages.Where(m => m.IsPinned && !m.IsDeleted).ToList();
    }

    public DirectMessage AddDirectMessage(string senderIp, string senderNodeId, string senderName, string receiverIp, string text)
    {
        var channelId = $"dm_{Guid.NewGuid().ToString("N")[..8]}_{receiverIp}";

        _rwLock.EnterWriteLock();
        try
        {
            var channelMsgs = _channelMessages.GetOrAdd(channelId, _ => new ConcurrentBag<ChannelMessage>());

            var message = new ChannelMessage
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                ChannelId = channelId,
                SenderIp = senderIp,
                SenderNodeId = senderNodeId,
                SenderName = senderName,
                Text = text,
                Timestamp = DateTime.UtcNow,
                IsEdited = false,
                IsDeleted = false
            };

            channelMsgs.Add(message);

            while (channelMsgs.Count > MaxDirectMessages)
            {
                if (channelMsgs.TryTake(out var oldest))
                {
                    _messageToChannelIndex.TryRemove(oldest.Id, out _);
                }
            }

            return new DirectMessage
            {
                Id = message.Id,
                SenderIp = senderIp,
                SenderNodeId = senderNodeId,
                SenderName = senderName,
                ReceiverIp = receiverIp,
                Text = text,
                Timestamp = DateTime.UtcNow
            };
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public IReadOnlyList<DirectMessage> GetDirectMessages(string receiverIp, int limit = 50)
    {
        var result = new List<DirectMessage>();

        _rwLock.EnterReadLock();
        try
        {
            foreach (var kvp in _directMessages)
            {
                if (kvp.Key.EndsWith($"_{receiverIp}"))
                {
                    foreach (var msg in kvp.Value)
                    {
                        result.Add(msg);
                        if (result.Count >= limit)
                            break;
                    }
                }
                if (result.Count >= limit)
                    break;
            }
        }
        finally
        {
            _rwLock.ExitReadLock();
        }

        result.Sort((a, b) => b.Timestamp.CompareTo(a.Timestamp));
        return result.Take(limit).ToList();
    }

    public void AddDirectMessageRecord(string channelId, DirectMessage message)
    {
        _directMessages.AddOrUpdate(channelId, _ => new ConcurrentBag<DirectMessage>(), (_, bag) =>
        {
            bag.Add(message);
            return bag;
        });
    }

    public void MarkAllAsReadForNetwork(string networkName)
    {
        _rwLock.EnterWriteLock();
        try
        {
            if (!_networkChannels.TryGetValue(networkName, out var channels))
                return;

            foreach (var channel in channels)
            {
                _unreadCounts.TryRemove(channel.Id, out _);
            }
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public void DeleteNetwork(string networkName)
    {
        _rwLock.EnterWriteLock();
        try
        {
            if (!_networkChannels.TryGetValue(networkName, out var channels))
                return;

            foreach (var channel in channels)
            {
                _channelMessages.TryRemove(channel.Id, out _);
                _messageToChannelIndex.Remove(channel.Id, out _);
            }

            _networkChannels.TryRemove(networkName, out _);
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public IReadOnlyList<string> GetNetworkNames()
    {
        return _networkChannels.Keys.ToList();
    }

    public bool NetworkExists(string networkName)
    {
        return _networkChannels.ContainsKey(networkName);
    }

    public int GetMessageCount(string channelId)
    {
        if (!_channelMessages.TryGetValue(channelId, out var messages))
            return 0;

        return messages.Count;
    }

    public IReadOnlyList<ChannelMessage> SearchMessages(string networkName, string query, int limit = 50)
    {
        try
        {
            _rwLock.EnterReadLock();
            try
            {
                var results = new List<ChannelMessage>();
                if (!_networkChannels.TryGetValue(networkName, out var channels)) return results;
                var channelIds = channels.Select(c => c.Id).ToHashSet();
            
                foreach (var kvp in _channelMessages)
                {
                    if (!channelIds.Contains(kvp.Key)) continue;
                    if (!_channelMessages.TryGetValue(kvp.Key, out var msgs)) continue;
                    
                    var msgsList = msgs.ToList();
                    for (int i = 0; i < msgsList.Count; i++)
                    {
                        var m = msgsList[i];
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
            finally
            {
                _rwLock.ExitReadLock();
            }
        }
        catch (Exception ex)
        {
            return new List<ChannelMessage>();
        }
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

    public void CreateDefaultChannels(string networkName)
    {
        var generalChannel = new Channel
        {
            Id = "general",
            Name = "general",
            Type = "text",
            IsDefault = true,
            CreatedAt = DateTime.UtcNow
        };

        _networkChannels.GetOrAdd(networkName, _ => new List<Channel>()).Add(generalChannel);
        _channelMessages.GetOrAdd("general", _ => new ConcurrentBag<ChannelMessage>());
    }

    public bool AddReaction(string channelId, string messageId, string emoji, string reactorIp)
    {
        _rwLock.EnterWriteLock();
        try
        {
            if (!_channelMessages.TryGetValue(channelId, out var messages))
                return false;

            var msg = messages.FirstOrDefault(m => m.Id == messageId);
            if (msg == null)
                return false;

            if (!msg.Reactions.TryGetValue(emoji, out var reactors))
            {
                reactors = new List<string>();
                msg.Reactions[emoji] = reactors;
            }

            if (!reactors.Contains(reactorIp))
                reactors.Add(reactorIp);

            return true;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public bool RemoveReaction(string channelId, string messageId, string emoji, string reactorIp)
    {
        _rwLock.EnterWriteLock();
        try
        {
            if (!_channelMessages.TryGetValue(channelId, out var messages))
                return false;

            var msg = messages.FirstOrDefault(m => m.Id == messageId);
            if (msg == null)
                return false;

            if (msg.Reactions.TryGetValue(emoji, out var reactors))
            {
                reactors.Remove(reactorIp);
                if (reactors.Count == 0)
                    msg.Reactions.Remove(emoji);
            }

            return true;
        }
        finally
        {
            _rwLock.ExitWriteLock();
        }
    }

    public IReadOnlyList<ChannelMessage> GetMessages(string channelId, int limit = 50)
    {
        return GetChannelMessages(channelId, limit);
    }

    public IReadOnlyDictionary<string, DirectMessage> GetDmConversations()
    {
        var result = new Dictionary<string, DirectMessage>();

        _rwLock.EnterReadLock();
        try
        {
            foreach (var kvp in _directMessages)
            {
                foreach (var msg in kvp.Value)
                {
                    if (!result.ContainsKey(kvp.Key))
                        result[kvp.Key] = msg;
                }
            }
        }
        finally
        {
            _rwLock.ExitReadLock();
        }

        return result;
    }
}

public sealed class ChannelMessagesResult
{
    public IReadOnlyList<ChannelMessage> Messages { get; init; }
    public bool HasPrevious { get; init; }
    public bool HasNext { get; init; }
    public string? FirstCursor { get; init; }
    public string? LastCursor { get; init; }
    
    public ChannelMessagesResult(
        IReadOnlyList<ChannelMessage> messages,
        bool hasPrevious,
        bool hasNext,
        string? firstCursor,
        string? lastCursor)
    {
        Messages = messages;
        HasPrevious = hasPrevious;
        HasNext = hasNext;
        FirstCursor = firstCursor;
        LastCursor = lastCursor;
    }
}

public sealed class DirectMessagesResult
{
    public IReadOnlyList<DirectMessage> Messages { get; init; }
    public bool HasPrevious { get; init; }
    public bool HasNext { get; init; }
    public string? FirstCursor { get; init; }
    public string? LastCursor { get; init; }
    
    public DirectMessagesResult(
        IReadOnlyList<DirectMessage> messages,
        bool hasPrevious,
        bool hasNext,
        string? firstCursor,
        string? lastCursor)
    {
        Messages = messages;
        HasPrevious = hasPrevious;
        HasNext = hasNext;
        FirstCursor = firstCursor;
        LastCursor = lastCursor;
    }
}
