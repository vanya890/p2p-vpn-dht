using System.Buffers.Binary;
using System.Text;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;
using P2pVpnDht.Transport;
using P2pVpnDht.Logging;

namespace P2pVpnDht.Features;

public sealed class ChatService
{
    private readonly Node _node;
    private readonly ILogger _logger;
    private readonly Queue<ChatMessage> _history = new();
    private const int MaxHistoryCapacity = 1000;
    private readonly Dictionary<string, DateTime> _typingUsers = new();
    private readonly object _lock = new();

    public event Action<ChatMessage>? OnMessageReceived;
    public event Action<string, string>? OnTypingReceived;

    public IReadOnlyList<ChatMessage> History { get { lock (_lock) return _history.ToList(); } }

    public ChatService(Node node, ILogger logger)
    {
        _node = node;
        _logger = logger;
    }

    public async Task SendAsync(string text, CancellationToken ct = default)
    {
        var msg = new ChatMessage
        {
            SenderId = _node.NodeIdHex,
            SenderIp = _node.VirtualIp,
            Text = text,
            Timestamp = DateTime.UtcNow
        };

        lock (_lock)
        {
            _history.Enqueue(msg);
            while (_history.Count > MaxHistoryCapacity)
                _history.Dequeue();
        }

        var payload = SerializeMessage(msg);
        await _node.BroadcastMessageAsync(payload, ct);
        _logger.LogInformation("Chat sent: [length={Length} chars]", text.Length);
    }

    public void HandleMessage(byte[] data)
    {
        try
        {
            var msg = DeserializeMessage(data);
            lock (_lock)
            {
                _history.Enqueue(msg);
                while (_history.Count > MaxHistoryCapacity)
                    _history.Dequeue();
            }

            _logger.LogInformation("Chat received from {Ip}: [length={Length} chars]", msg.SenderIp.MaskIp(), msg.Text.Length);
            OnMessageReceived?.Invoke(msg);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to parse chat message");
        }
    }

    public void HandleTypingIndicator(string senderKey, string text)
    {
        lock (_lock)
        {
            _typingUsers[senderKey] = DateTime.UtcNow;
        }
        OnTypingReceived?.Invoke(senderKey, text);
    }

    public List<string> GetTypingUsers()
    {
        lock (_lock)
        {
            var cutoff = DateTime.UtcNow.AddSeconds(-5);
            var stale = _typingUsers.Where(kv => kv.Value < cutoff).Select(kv => kv.Key).ToList();
            foreach (var key in stale) _typingUsers.Remove(key);
            return _typingUsers.Keys.ToList();
        }
    }

    public static bool IsChatMessage(byte[] packet)
    {
        return packet.Length > 0 && packet[0] == Constants.MsgChat;
    }

    private static byte[] SerializeMessage(ChatMessage msg)
    {
        var textBytes = Encoding.UTF8.GetBytes(msg.Text);
        var senderBytes = Encoding.UTF8.GetBytes(msg.SenderIp);
        var packet = new byte[1 + 2 + 2 + senderBytes.Length + 2 + textBytes.Length];

        packet[0] = Constants.MsgChat;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1), Constants.ChatVersion);

        var offset = 3;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(offset), (ushort)senderBytes.Length);
        offset += 2;
        senderBytes.CopyTo(packet, offset);
        offset += senderBytes.Length;

        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(offset), (ushort)textBytes.Length);
        offset += 2;
        textBytes.CopyTo(packet, offset);

        return packet;
    }

    private static ChatMessage DeserializeMessage(byte[] data)
    {
        // Минимум: 1 (тип) + 2 (версия) + 2 (senderLen) + 2 (textLen) = 7 байт
        if (data.Length < 7)
            throw new ArgumentException("Chat message too short");

        var offset = 3;
        var senderLen = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));
        offset += 2;

        if (offset + senderLen + 2 > data.Length)
            throw new ArgumentException("Chat message sender length exceeds buffer");

        var senderIp = Encoding.UTF8.GetString(data.AsSpan(offset, senderLen));
        offset += senderLen;

        var textLen = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));
        offset += 2;

        if (offset + textLen > data.Length)
            throw new ArgumentException("Chat message text length exceeds buffer");

        var text = Encoding.UTF8.GetString(data.AsSpan(offset, textLen));

        return new ChatMessage
        {
            SenderIp = senderIp,
            Text = text,
            Timestamp = DateTime.UtcNow
        };
    }
}

public sealed record ChatMessage
{
    public string SenderId { get; init; } = "";
    public string SenderIp { get; init; } = "";
    public string Text { get; init; } = "";
    public DateTime Timestamp { get; init; }
}
