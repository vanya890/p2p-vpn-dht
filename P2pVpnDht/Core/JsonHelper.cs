using System.Text.Json;

namespace P2pVpnDht.Core;

/// <summary>
/// Shared JSON serialization options and helpers.
/// </summary>
public static class JsonHelper
{
    public static readonly JsonSerializerOptions CamelCase = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static string Serialize(object obj)
    {
        return JsonSerializer.Serialize(obj, CamelCase);
    }

    public static string Serialize<T>(T obj)
    {
        return JsonSerializer.Serialize(obj, CamelCase);
    }

    public static T? Deserialize<T>(string json)
    {
        return JsonSerializer.Deserialize<T>(json, CamelCase);
    }

    public static T? Deserialize<T>(byte[] data)
    {
        return JsonSerializer.Deserialize<T>(data, CamelCase);
    }

    public static JsonDocument Parse(string json)
    {
        return JsonDocument.Parse(json);
    }
}
