using System.Text;
using System.Text.Json;

namespace P2pVpnDht.Bridge;

public sealed class StaticFileHelper
{
    public static string GetContentType(string path)
    {
        var ext = System.IO.Path.GetExtension(path).ToLower();
        return ext switch
        {
            ".html" => "text/html",
            ".js" => "application/javascript",
            ".css" => "text/css",
            ".json" => "application/json",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".svg" => "image/svg+xml",
            ".ico" => "image/x-icon",
            ".mp3" => "audio/mpeg",
            ".mp4" => "video/mp4",
            ".pdf" => "application/pdf",
            ".txt" => "text/plain",
            ".zip" => "application/zip",
            _ => "application/octet-stream"
        };
    }

    public static bool IsImageFile(string path)
    {
        var ext = System.IO.Path.GetExtension(path).ToLower();
        return ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg";
    }

    public static bool IsVideoFile(string path)
    {
        var ext = System.IO.Path.GetExtension(path).ToLower();
        return ext is ".mp4" or ".webm" or ".ogg";
    }
}
