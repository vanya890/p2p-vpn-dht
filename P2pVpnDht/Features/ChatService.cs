using System.Buffers.Binary;
using System.Text;
using Microsoft.Extensions.Logging;
using P2pVpnDht.Core;
using P2pVpnDht.Transport;

namespace P2pVpnDht.Features;

/// <summary>
/// In-band chat: sends text messages between peers over the VPN tunnel.
/// Message type 0x04 = chat text message.
/// </summary>
public sealed class ChatService
{
    private readonly Node _node;
    private readonly ILogger _logger;
    private readonly List<ChatMessage> _history = new();
    private readonly object _lock = new();

    public event Action<ChatMessage>? OnMessageReceived;

    public IReadOnlyList<ChatMessage> History { get { lock (_lock) return _history.ToList(); } }

    public ChatService(Node node, ILogger logger)
    {
        _node = node;
        _logger = logger;
    }

    /// <summary>
    /// Sends a chat message to all connected peers.
    /// </summary>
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
            _history.Add(msg);
        }

        var payload = SerializeMessage(msg);

        foreach (var conn in _node.Connections.Values)
        {
            try
            {
                await _node.SendDataAsync(conn.VirtualIp, payload, ct);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to send chat to {Ip}", conn.VirtualIp);
            }
        }

        _logger.LogInformation("Chat sent: {Text}", text);
    }

    /// <summary>
    /// Handles incoming chat message data.
    /// </summary>
    public void HandleMessage(byte[] data)
    {
        try
        {
            var msg = DeserializeMessage(data);
            lock (_lock)
            {
                _history.Add(msg);
                if (_history.Count > 1000)
                    _history.RemoveAt(0);
            }

            Console.ForegroundColor = ConsoleColor.Magenta;
            Console.WriteLine($"  [Chat] {msg.SenderIp}: {msg.Text}");
            Console.ResetColor();

            OnMessageReceived?.Invoke(msg);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to parse chat message");
        }
    }

    public static bool IsChatMessage(byte[] packet)
    {
        return packet.Length > 5 &&
               packet[0] == 0x04 &&
               BinaryPrimitives.ReadUInt16BigEndian(packet[1..]) == 0x0001;
    }

    private static byte[] SerializeMessage(ChatMessage msg)
    {
        var textBytes = Encoding.UTF8.GetBytes(msg.Text);
        var senderBytes = Encoding.UTF8.GetBytes(msg.SenderIp);
        var packet = new byte[1 + 2 + senderBytes.Length + 2 + textBytes.Length + 8];

        packet[0] = 0x04; // Chat type
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1), 0x0001); // Version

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
        var offset = 3; // skip type + version
        var senderLen = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));
        offset += 2;
        var senderIp = Encoding.UTF8.GetString(data.AsSpan(offset, senderLen));
        offset += senderLen;

        var textLen = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));
        offset += 2;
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
