using System.Security.Cryptography;

namespace P2pVpnDht.Crypto;

/// <summary>
/// Simplified handshake: both sides generate ECDH keypair, exchange public keys,
/// derive shared secret with HKDF, and create a CipherSession.
/// </summary>
public sealed class NoiseHandshake : IDisposable
{
    private readonly ECDiffieHellman _ecdh;
    private byte[]? _peerPublicKeyBytes;
    private bool _completed;

    public NoiseHandshake()
    {
        _ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
    }

    /// <summary>
    /// Returns 64-byte public key: X(32) || Y(32)
    /// </summary>
    public byte[] LocalPublicKey
    {
        get
        {
            var p = _ecdh.ExportParameters(false);
            var result = new byte[64];
            p.Q.X!.CopyTo(result, 0);
            p.Q.Y!.CopyTo(result, 32);
            return result;
        }
    }

    public bool IsComplete => _completed;

    /// <summary>
    /// Initiator: creates message = myPubKey(64). The responder's public key is
    /// learned from the handshake response (see CompleteInitiator), so it is not
    /// required up front.
    /// </summary>
    public byte[] CreateInitiatorMessage(byte[]? remotePublicKey64 = null)
    {
        if (remotePublicKey64 != null)
        {
            if (remotePublicKey64.Length != 64)
                throw new ArgumentException("Public key must be exactly 64 bytes (X||Y)");
            _peerPublicKeyBytes = remotePublicKey64.ToArray();
        }
        return LocalPublicKey;
    }

    /// <summary>
    /// Responder: processes initiator message, returns myPubKey(64).
    /// </summary>
    public byte[] ProcessInitiatorMessage(byte[] message)
    {
        if (message.Length < 64)
            throw new ArgumentException("Message too short");

        _peerPublicKeyBytes = message[0..64].ToArray();
        _completed = true;
        return LocalPublicKey;
    }

    /// <summary>
    /// Initiator completes: call after receiving responder's message.
    /// </summary>
    public void CompleteInitiator(byte[] responderMessage)
    {
        if (responderMessage.Length < 64)
            throw new ArgumentException("Response too short");

        _peerPublicKeyBytes = responderMessage[0..64].ToArray();
        _completed = true;
    }

    /// <summary>
    /// Derives the shared secret from ECDH exchange.
    /// </summary>
    public byte[] GetSharedSecret()
    {
        if (_peerPublicKeyBytes == null || !_completed)
            throw new InvalidOperationException("Handshake not complete");

        var x = _peerPublicKeyBytes[0..32];
        var y = _peerPublicKeyBytes[32..64];

        var peerParams = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = x, Y = y }
        };

        using var peerEcdh = ECDiffieHellman.Create(peerParams);
        var sharedSecret = _ecdh.DeriveKeyFromHash(peerEcdh.PublicKey, HashAlgorithmName.SHA256);

        try
        {
            return HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                sharedSecret,
                32,
                salt: null,
                info: "p2p-vpn-session"u8.ToArray());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(sharedSecret);
        }
    }

    public void Dispose()
    {
        _ecdh.Dispose();
        if (_peerPublicKeyBytes != null)
            CryptographicOperations.ZeroMemory(_peerPublicKeyBytes);
    }
}
