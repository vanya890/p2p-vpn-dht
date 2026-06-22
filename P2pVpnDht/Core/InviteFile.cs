using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace P2pVpnDht.Core;

/// <summary>
/// Generates and parses .p2pvpn invite files for manual peer exchange.
/// Format: [4 bytes magic][2 bytes version][N bytes JSON payload][32 bytes HMAC-SHA256]
/// </summary>
public static class InviteFile
{
    private static readonly byte[] Magic = "P2PV"u8.ToArray();
    private const ushort CurrentVersion = 1;

    public static byte[] Generate(string networkName, string endpoint, byte[]? encryptionKey = null)
    {
        var payload = new
        {
            network = networkName,
            endpoint,
            created = DateTime.UtcNow,
            nodeId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16))
        };

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var jsonBytes = Encoding.UTF8.GetBytes(json);

        var hmac = HMACSHA256.HashData(encryptionKey ?? Encoding.UTF8.GetBytes(Constants.AppName), jsonBytes);

        var result = new byte[Magic.Length + 2 + jsonBytes.Length + hmac.Length];
        BinaryPrimitives.WriteUInt32BigEndian(result, BinaryPrimitives.ReadUInt32BigEndian(Magic));
        BinaryPrimitives.WriteUInt16BigEndian(result[4..], CurrentVersion);
        jsonBytes.CopyTo(result, 6);
        hmac.CopyTo(result, 6 + jsonBytes.Length);

        return result;
    }

    public static string GenerateShareCode(string networkName, string endpoint)
    {
        var code = $"{networkName}:{endpoint}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(code));
        var shortCode = Convert.ToHexString(hash[..4]).ToLower();
        return $"{networkName}-{shortCode}";
    }

    public static (string Network, string Endpoint)? Parse(byte[] data, byte[]? encryptionKey = null)
    {
        if (data.Length < 6 + 32)
            return null;

        var magic = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (magic != BinaryPrimitives.ReadUInt32BigEndian(Magic))
            return null;

        var version = BinaryPrimitives.ReadUInt16BigEndian(data[4..]);
        if (version > CurrentVersion)
            return null;

        var jsonBytes = data[6..^32];
        var hmac = data[^32..];

        var expectedHmac = HMACSHA256.HashData(encryptionKey ?? Encoding.UTF8.GetBytes(Constants.AppName), jsonBytes);
        if (!CryptographicOperations.FixedTimeEquals(hmac, expectedHmac))
            return null;

        var json = Encoding.UTF8.GetString(jsonBytes);
        var payload = JsonSerializer.Deserialize<JsonElement>(json);

        var network = payload.GetProperty("network").GetString() ?? "";
        var endpoint = payload.GetProperty("endpoint").GetString() ?? "";

        return (network, endpoint);
    }

    public static void SaveToFile(string filePath, byte[] inviteData)
    {
        File.WriteAllBytes(filePath, inviteData);
    }

    public static byte[]? LoadFromFile(string filePath)
    {
        if (!File.Exists(filePath)) return null;
        return File.ReadAllBytes(filePath);
    }
}
