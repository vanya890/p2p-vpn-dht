namespace P2pVpnDht.Crypto;

/// <summary>
/// Сессия шифрования на базе Noise Protocol (IK pattern).
/// ChaCha20-Poly1305 для шифрования данных.
/// </summary>
public sealed class CipherSession
{
    private readonly byte[] _sendKey;
    private readonly byte[] _recvKey;
    private ulong _sendSeq;
    private ulong _recvSeq;
    private readonly object _sendLock = new();
    private readonly object _recvLock = new();

    public CipherSession(byte[] sendKey, byte[] recvKey)
    {
        if (sendKey.Length != 32 || recvKey.Length != 32)
            throw new ArgumentException("Keys must be 32 bytes");
        _sendKey = sendKey;
        _recvKey = recvKey;
    }

    /// <summary>
    /// Шифрует пакет. Формат: seqNum(8) + nonce(24) + ciphertext.
    /// </summary>
    public byte[] Encrypt(ReadOnlySpan<byte> plaintext)
    {
        lock (_sendLock)
        {
            var seq = _sendSeq++;
            var nonce = BuildNonce(seq);

            // ChaCha20-Poly1305 encrypt
            var ciphertext = SecretAeadChaCha20Poly1305.Encrypt(plaintext, nonce, _sendKey);

            var result = new byte[8 + 24 + ciphertext.Length];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(result, seq);
            nonce.CopyTo(result.AsMemory(8));
            ciphertext.CopyTo(result.AsMemory(32));
            return result;
        }
    }

    /// <summary>
    /// Расшифровывает пакет. Проверяет sequence number для replay protection.
    /// </summary>
    public byte[] Decrypt(ReadOnlySpan<byte> encrypted)
    {
        if (encrypted.Length < 32)
            throw new ArgumentException("Encrypted data too short");

        lock (_recvLock)
        {
            var seq = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(encrypted);
            var nonce = encrypted.Slice(8, 24);
            var ciphertext = encrypted.Slice(32);

            // Replay protection
            if (seq <= _recvSeq)
                throw new InvalidOperationException("Replay detected or out-of-order");

            _recvSeq = seq;
            return SecretAeadChaCha20Poly1305.Decrypt(ciphertext, nonce, _recvKey);
        }
    }

    private static byte[] BuildNonce(ulong seq)
    {
        var nonce = new byte[24];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(nonce, seq);
        return nonce;
    }
}
