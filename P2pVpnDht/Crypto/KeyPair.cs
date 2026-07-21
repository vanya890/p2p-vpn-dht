using System.Security.Cryptography;

namespace P2pVpnDht.Crypto;

public sealed record KeyPair
{
    public byte[] PublicKey { get; init; } = new byte[64];
    public byte[] PrivateKey { get; init; } = new byte[32];

    public static KeyPair Generate()
    {
        var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var p = ecdh.ExportParameters(true);
        var priv = p.D!;
        var pub = new byte[64];
        p.Q.X!.CopyTo(pub, 0);
        p.Q.Y!.CopyTo(pub, 32);

        return new KeyPair
        {
            PublicKey = pub,
            PrivateKey = priv.ToArray()
        };
    }

    public static KeyPair FromPrivateKeyHex(string hex)
    {
        var bytes = Convert.FromHexString(hex);
        return FromPrivateKey(bytes);
    }

    /// <summary>
    /// Reconstructs a KeyPair from a raw 32-byte P-256 private key by performing
    /// the actual EC scalar multiplication to recover the public point. This is
    /// required so that a persisted identity keeps the same public key (and thus
    /// the same NodeId) across restarts — otherwise handshakes with known peers fail.
    /// </summary>
    public static KeyPair FromPrivateKey(byte[] privateKey32)
    {
        var parameters = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = privateKey32
        };

        using var ecdh = ECDiffieHellman.Create(parameters);
        var p = ecdh.ExportParameters(false);
        var pub = new byte[64];
        p.Q.X!.CopyTo(pub, 0);
        p.Q.Y!.CopyTo(pub, 32);

        return new KeyPair
        {
            PublicKey = pub,
            PrivateKey = privateKey32.ToArray()
        };
    }

    public string PrivateKeyHex => Convert.ToHexString(PrivateKey);
    public string PublicKeyHex => Convert.ToHexString(PublicKey);
}
