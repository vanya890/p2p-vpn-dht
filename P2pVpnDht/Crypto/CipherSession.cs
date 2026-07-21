using System.Buffers;
using System.Security.Cryptography;

namespace P2pVpnDht.Crypto;

public sealed class CipherSession
{
    private const int ReplayWindowSize = 64;

    private readonly byte[] _sendKey;
    private readonly byte[] _recvKey;
    private ulong _sendSeq;
    private readonly object _sendLock = new();
    private readonly object _recvLock = new();

    /// <summary>
    /// Максимальный принятый номер последовательности.
    /// Начальное значение 0 означает, что ни один пакет ещё не принят.
    /// </summary>
    private ulong _recvSeqMax;

    /// <summary>
    /// Битовая маска принятых пакетов в окне [_recvSeqMax - 63 .. _recvSeqMax].
    /// Бит 0 соответствует _recvSeqMax, бит 1 — (_recvSeqMax - 1) и т.д.
    /// </summary>
    private ulong _replayBitmap;

    /// <summary>
    /// Флаг, что хотя бы один пакет уже был принят.
    /// </summary>
    private bool _recvInitialized;

    public CipherSession(byte[] sendKey, byte[] recvKey)
    {
        if (sendKey.Length != 32 || recvKey.Length != 32)
            throw new ArgumentException("Keys must be 32 bytes");
        _sendKey = sendKey;
        _recvKey = recvKey;
    }

    private const int MaxCipherBufferSize = 4096;

    public byte[] Encrypt(ReadOnlySpan<byte> plaintext)
    {
        lock (_sendLock)
        {
            var seq = _sendSeq++;
            var result = new byte[8 + 12 + 16 + plaintext.Length];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(result, seq);

            Span<byte> nonce = stackalloc byte[12];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(nonce, seq);

            bool usePool = plaintext.Length > MaxCipherBufferSize;
            byte[]? ciphertextBuf = null;
            try
            {
                Span<byte> tag = stackalloc byte[16];
                Span<byte> cipherSpan;
                
                byte[]? temporaryArray = null;
                if (usePool)
                {
                    ciphertextBuf = ArrayPool<byte>.Shared.Rent(plaintext.Length);
                    cipherSpan = ciphertextBuf.AsSpan(0, plaintext.Length);
                }
                else
                {
                    temporaryArray = plaintext.Length <= 256 ? new byte[256] : new byte[plaintext.Length];
                    cipherSpan = temporaryArray;
                }
                
                using var aes = new AesGcm(_sendKey, 16);
                aes.Encrypt(nonce, plaintext, cipherSpan, tag);

                nonce.CopyTo(result.AsSpan(8));
                tag.CopyTo(result.AsSpan(20));
                cipherSpan.CopyTo(result.AsSpan(36));
                
                if (!usePool && temporaryArray != null)
                    Array.Clear(temporaryArray, 0, temporaryArray.Length);
            }
            finally
            {
                if (usePool && ciphertextBuf != null)
                    ArrayPool<byte>.Shared.Return(ciphertextBuf);
            }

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

            // Проверка скользящего окна реплей-защиты
            if (_recvInitialized)
            {
                if (seq > _recvSeqMax)
                {
                    // Новый пакет опережает окно — сдвигаем
                    var shift = seq - _recvSeqMax;
                    if (shift >= ReplayWindowSize)
                        _replayBitmap = 0;
                    else
                        _replayBitmap <<= (int)shift;

                    _recvSeqMax = seq;
                    _replayBitmap |= 1; // Помечаем текущий seq как принятый (бит 0)
                }
                else
                {
                    // Пакет в рамках окна или старше
                    var diff = _recvSeqMax - seq;
                    if (diff >= ReplayWindowSize)
                        throw new InvalidOperationException("Replay detected: packet too old");

                    var bit = 1UL << (int)diff;
                    if ((_replayBitmap & bit) != 0)
                        throw new InvalidOperationException("Replay detected: duplicate packet");

                    _replayBitmap |= bit;
                }
            }
            else
            {
                // Первый принятый пакет
                _recvSeqMax = seq;
                _replayBitmap = 1;
                _recvInitialized = true;
            }

            bool usePool = ciphertext.Length > MaxCipherBufferSize;
            byte[]? plaintextBuf = null;
            try
            {
                Span<byte> plainSpan;
                
                byte[]? temporaryArray = null;
                if (usePool)
                {
                    plaintextBuf = ArrayPool<byte>.Shared.Rent(ciphertext.Length);
                    plainSpan = plaintextBuf.AsSpan(0, ciphertext.Length);
                }
                else
                {
                    temporaryArray = ciphertext.Length <= 256 ? new byte[256] : new byte[ciphertext.Length];
                    plainSpan = temporaryArray;
                }
                
                using var aes = new AesGcm(_recvKey, 16);
                aes.Decrypt(nonce, ciphertext, tag, plainSpan);
                var plaintext = new byte[ciphertext.Length];
                plainSpan.CopyTo(plaintext);
                if (!usePool && temporaryArray != null)
                    Array.Clear(temporaryArray, 0, temporaryArray.Length);
                return plaintext;
            }
            finally
            {
                if (usePool && plaintextBuf != null)
                    ArrayPool<byte>.Shared.Return(plaintextBuf);
            }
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
