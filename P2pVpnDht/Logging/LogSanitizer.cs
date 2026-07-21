using System.Net;
using System.Text;
using System.IO;

namespace P2pVpnDht.Logging;

public static class LogSanitizer
{
    private const int MaxChatMessageLength = 100;

    public static string MaskIpAddress(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return input;

        var ipRegex = new System.Text.RegularExpressions.Regex(
            @"\b(?:(?:25[0-5]|2[0-4][0-9]|[01]?[0-9][0-9]?)\.){3}(?:25[0-5]|2[0-4][0-9]|[01]?[0-9][0-9]?)\b");
        
        return ipRegex.Replace(input, "XXX.XXX.XXX.XXX");
    }

    public static string SanitizeFilePath(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return input;

        return Path.GetFileName(input);
    }

    public static string MaskNodeId(string nodeId)
    {
        if (string.IsNullOrEmpty(nodeId))
            return nodeId;

        if (nodeId.Length <= 4)
            return nodeId;

        return nodeId.Substring(0, 4) + "****";
    }

    public static string TruncateChatMessage(string message)
    {
        if (string.IsNullOrEmpty(message))
            return message;

        if (message.Length <= MaxChatMessageLength)
            return message;

        return message.Substring(0, MaxChatMessageLength) + $" [length={message.Length} chars]";
    }

    public static string MaskInviteCode(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return input;

        var pattern = @"[A-Z0-9]{4}-[A-Z0-9]{4}-[A-Z0-9]{4}";
        return new System.Text.RegularExpressions.Regex(pattern).Replace(input, "[FORMAT: XXXX-XXXX-XXXX]");
    }

    public static string SanitizeLogMessage(string message)
    {
        if (string.IsNullOrEmpty(message))
            return message;

        var result = message;
        result = MaskIpAddress(result);
        result = SanitizeFilePath(result);
        result = MaskInviteCode(result);
        return result;
    }

    public static string MaskIp(this string ip)
    {
        if (string.IsNullOrWhiteSpace(ip))
            return ip ?? string.Empty;

        var parts = ip.Split(':');
        if (parts.Length > 1)
        {
            var ipPart = parts[0];
            var port = parts[1];
            var maskedIp = MaskIpAddress(ipPart);
            return $"{maskedIp}:{port}";
        }

        return MaskIpAddress(ip);
    }
}
