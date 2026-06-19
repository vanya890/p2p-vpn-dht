using System.Security.Cryptography;

namespace P2pVpnDht.Crypto;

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

    public byte[] Encrypt(ReadOnlySpan<byte> plaintext)
    {
        lock (_sendLock)
        {
            var seq = _sendSeq++;
            var nonce = new byte[12];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(nonce, seq);

            var ciphertext = new byte[plaintext.Length];
            var tag = new byte[16];

            using var aes = new AesGcm(_sendKey, 16);
            aes.Encrypt(nonce, plaintext, ciphertext, tag);

            var result = new byte[8 + 12 + 16 + ciphertext.Length];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(result, seq);
            nonce.CopyTo(result.AsMemory(8));
            tag.CopyTo(result.AsMemory(20));
            ciphertext.CopyTo(result.AsMemory(36));
            return result;
        }
    }

    public byte[] Decrypt(ReadOnlySpan<byte> encrypted)
    {
        if (encrypted.Length < 36)
            throw new ArgumentException("Encrypted data too short");

        lock (_recvLock)
        {
            var seq = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(encrypted);
            var nonce = encrypted.Slice(8, 12);
            var tag = encrypted.Slice(20, 16);
            var ciphertext = encrypted.Slice(36);

            if (seq < _recvSeq)
                throw new InvalidOperationException("Replay detected or out-of-order");

            _recvSeq = seq + 1;

            var plaintext = new byte[ciphertext.Length];
            using var aes = new AesGcm(_recvKey, 16);
            aes.Decrypt(nonce, ciphertext, tag, plaintext);
            return plaintext;
        }
    }

    public static void DeriveKeys(byte[] sharedSecret, out byte[] sendKey, out byte[] recvKey)
    {
        sendKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, sharedSecret, 32, salt: null, info: "p2p-vpn-send"u8.ToArray());
        recvKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, sharedSecret, 32, salt: null, info: "p2p-vpn-recv"u8.ToArray());
    }

    public static CipherSession FromSharedSecret(byte[] sharedSecret, bool initiator)
    {
        DeriveKeys(sharedSecret, out var key1, out var key2);
        return initiator ? new CipherSession(key1, key2) : new CipherSession(key2, key1);
    }
}
