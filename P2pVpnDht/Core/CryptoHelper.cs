using System.Security.Cryptography;

namespace P2pVpnDht.Core;

/// <summary>
/// Shared cryptographic utilities.
/// </summary>
public static class CryptoHelper
{
    public static byte[] GenerateRandomBytes(int length)
    {
        var buffer = new byte[length];
        RandomNumberGenerator.Fill(buffer);
        return buffer;
    }

    public static string ToHex(byte[] data) => Convert.ToHexString(data);

    public static string ToHexShort(byte[] data, int chars = 16)
    {
        var hex = Convert.ToHexString(data);
        return hex.Length > chars ? hex[..chars] : hex;
    }

    public static byte[] FromHex(string hex)
    {
        return Convert.FromHexString(hex);
    }

    public static byte[] HashSha256(byte[] data)
    {
        return SHA256.HashData(data);
    }

    public static byte[] HashSha256(string text)
    {
        return SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text));
    }

    public static bool ConstantTimeEquals(byte[] a, byte[] b)
    {
        return CryptographicOperations.FixedTimeEquals(a, b);
    }
}
