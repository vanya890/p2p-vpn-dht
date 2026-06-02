using Sodium;

namespace P2pVpnDht.Crypto;

/// <summary>
/// Ed25519 ключевая пара для идентификации узла.
/// </summary>
public sealed record KeyPair
{
    public byte[] PublicKey { get; init; } = new byte[32];
    public byte[] PrivateKey { get; init; } = new byte[64];

    public static KeyPair Generate()
    {
        var kp = PublicKeyAuth.GenerateKeyPair();
        return new KeyPair
        {
            PublicKey = kp.PublicKey,
            PrivateKey = kp.PrivateKey
        };
    }

    public static KeyPair FromPrivateKeyHex(string hex)
    {
        var bytes = Convert.FromHexString(hex);
        if (bytes.Length != 64)
            throw new ArgumentException("Private key must be 64 bytes (128 hex chars)");

        var kp = PublicKeyAuth.GenerateKeyPair(); // placeholder, real extract needed
        return new KeyPair
        {
            PrivateKey = bytes,
            PublicKey = bytes.AsSpan(32, 32).ToArray() // Ed25519: last 32 bytes = public key
        };
    }

    public string PrivateKeyHex => Convert.ToHexString(PrivateKey);
    public string PublicKeyHex => Convert.ToHexString(PublicKey);
}
