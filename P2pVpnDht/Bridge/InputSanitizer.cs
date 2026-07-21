using System.Text;
using System.Text.RegularExpressions;

namespace P2pVpnDht.Bridge;

public static class InputSanitizer
{
    private static readonly Regex PathTraversalRegex = new(@"(\.\./|\.\.\\|~|\\\\|//)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex InvalidFilePathCharsRegex = new(@"[<>:\""|?*\\[\]]", RegexOptions.Compiled);
    private static readonly Regex ControlCharsRegex = new(@"[\x00-\x1F\x7F-\x9F]", RegexOptions.Compiled);
    private static readonly Regex UnsafeChatCharsRegex = new(@"[<>\""'&]", RegexOptions.Compiled);
    private static readonly Regex NetworkNameRegex = new(@"^[a-zA-Z0-9_-]+$", RegexOptions.Compiled);

    public static string SanitizeChatMessage(string input)
    {
        if (string.IsNullOrEmpty(input))
            return input ?? "";

        string sanitized = input;

        sanitized = ControlCharsRegex.Replace(sanitized, "");
        sanitized = UnsafeChatCharsRegex.Replace(sanitized, ReplaceUnsafeChar);

        int maxLength = 10000;
        if (sanitized.Length > maxLength)
            sanitized = sanitized.Substring(0, maxLength);

        return sanitized.Trim();
    }

    private static string ReplaceUnsafeChar(Match match)
    {
        return match.Value switch
        {
            "<" => "&lt;",
            ">" => "&gt;",
            "\"" => "&quot;",
            "'" => "&#x27;",
            "&" => "&amp;",
            _ => match.Value
        };
    }

    public static string SanitizeFilePath(string input)
    {
        if (string.IsNullOrEmpty(input))
            return input ?? "";

        string sanitized = input;

        if (PathTraversalRegex.IsMatch(sanitized))
            throw new InvalidOperationException("Path traversal detected");

        sanitized = InvalidFilePathCharsRegex.Replace(sanitized, "");

        if (sanitized.Length == 0)
            throw new InvalidOperationException("Invalid file path");

        sanitized = sanitized.Trim();

        if (PathTraversalRegex.IsMatch(sanitized))
            throw new InvalidOperationException("Path traversal detected");

        return sanitized;
    }

    public static string SanitizeNetworkName(string input)
    {
        if (string.IsNullOrEmpty(input))
            return input ?? "";

        string sanitized = input.Trim();

        if (!NetworkNameRegex.IsMatch(sanitized))
            throw new InvalidOperationException("Network name contains invalid characters. Only alphanumeric characters, hyphens, and underscores are allowed.");

        int maxLength = 64;
        if (sanitized.Length > maxLength)
            sanitized = sanitized.Substring(0, maxLength);

        return sanitized;
    }
}
