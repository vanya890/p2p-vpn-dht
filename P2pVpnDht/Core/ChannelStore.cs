using System.Collections.Concurrent;

namespace P2pVpnDht.Core;

public sealed class Channel
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; init; } = "";
    public string Type { get; init; } = "text";
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
}

public sealed class ChannelMessage
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public string ChannelId { get; init; } = "";
    public string SenderIp { get; init; } = "";
    public string SenderName { get; init; } = "";
    public string Text { get; init; } = "";
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
}

public sealed class ChannelStore
{
    private readonly ConcurrentDictionary<string, List<Channel>> _networkChannels = new();
    private readonly ConcurrentDictionary<string, List<ChannelMessage>> _channelMessages = new();
    private readonly object _lock = new();
    private const int MaxMessagesPerChannel = 500;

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

    public void DeleteChannel(string networkName, string channelId)
    {
        lock (_lock)
        {
            if (_networkChannels.TryGetValue(networkName, out var channels))
            {
                var ch = channels.FirstOrDefault(c => c.Id == channelId);
                if (ch != null)
                {
                    channels.Remove(ch);
                    _channelMessages.TryRemove(ch.Id, out _);
                }
            }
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
    }

    public IReadOnlyList<ChannelMessage> GetMessages(string channelId, int limit = 50)
    {
        lock (_lock)
        {
            if (!_channelMessages.TryGetValue(channelId, out var msgs))
                return Array.Empty<ChannelMessage>();
            return msgs.TakeLast(limit).ToList();
        }
    }

    private void CreateDefaultChannels(string networkName)
    {
        _networkChannels[networkName] = new List<Channel>
        {
            new() { Id = "general", Name = "general", Type = "text" },
            new() { Id = "voice", Name = "voice-chat", Type = "voice" },
        };
        foreach (var ch in _networkChannels[networkName])
            _channelMessages[ch.Id] = new List<ChannelMessage>();
    }
}
