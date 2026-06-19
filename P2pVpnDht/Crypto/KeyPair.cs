using System.Security.Cryptography;

namespace P2pVpnDht.Crypto;

public sealed record KeyPair
{
    public byte[] PublicKey { get; init; } = new byte[64];
    public byte[] PrivateKey { get; init; } = new byte[32];

    public static KeyPair Generate()
    {
        var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var priv = ecdh.ExportPkcs8PrivateKey();
        var p = ecdh.ExportParameters(false);
        var pub = new byte[64];
        p.Q.X!.CopyTo(pub, 0);
        p.Q.Y!.CopyTo(pub, 32);

        return new KeyPair
        {
            PublicKey = pub,
            PrivateKey = SHA256.HashData(priv)
        };
    }

    public static KeyPair FromPrivateKeyHex(string hex)
    {
        var bytes = Convert.FromHexString(hex);
        return new KeyPair
        {
            PrivateKey = bytes,
            PublicKey = SHA256.HashData(bytes)
        };
    }

    public string PrivateKeyHex => Convert.ToHexString(PrivateKey);
    public string PublicKeyHex => Convert.ToHexString(PublicKey);
}
