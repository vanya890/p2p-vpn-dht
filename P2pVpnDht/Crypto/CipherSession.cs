using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace P2pVpnDht.Crypto;

/// <summary>
/// Per-peer AES-256-GCM session with a 64-packet anti-replay window.
/// The packet sequence is authenticated by GCM and replay state is committed
/// only after successful authentication.
/// </summary>
public sealed class CipherSession
{
    private const int ReplayWindowSize = 64;
    private const int MaxCipherBufferSize = 4096;
    private const int SequenceLength = 8;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int HeaderLength = SequenceLength + NonceLength + TagLength;

    private readonly byte[] _sendKey;
    private readonly byte[] _recvKey;
    private ulong _sendSeq;
    private readonly object _sendLock = new();
    private readonly object _recvLock = new();

    private ulong _recvSeqMax;
    private ulong _replayBitmap;
    private bool _recvInitialized;

    public CipherSession(byte[] sendKey, byte[] recvKey)
    {
        ArgumentNullException.ThrowIfNull(sendKey);
        ArgumentNullException.ThrowIfNull(recvKey);

        if (sendKey.Length != 32 || recvKey.Length != 32)
            throw new ArgumentException("AES-256-GCM session keys must be exactly 32 bytes.");

        _sendKey = sendKey.ToArray();
        _recvKey = recvKey.ToArray();
    }

    public byte[] Encrypt(ReadOnlySpan<byte> plaintext)
    {
        lock (_sendLock)
        {
            // AES-GCM nonce reuse is catastrophic. Require a new session before
            // the sequence counter can wrap.
            if (_sendSeq == ulong.MaxValue)
                throw new InvalidOperationException("Session sequence exhausted; establish a new session.");

            var sequence = _sendSeq++;
            var result = new byte[HeaderLength + plaintext.Length];
            BinaryPrimitives.WriteUInt64BigEndian(result.AsSpan(0, SequenceLength), sequence);

            Span<byte> nonce = stackalloc byte[NonceLength];
            nonce.Clear();
            BinaryPrimitives.WriteUInt64BigEndian(nonce[..SequenceLength], sequence);

            byte[]? rentedBuffer = null;
            byte[]? temporaryBuffer = null;

            try
            {
                Span<byte> ciphertext;
                if (plaintext.Length > MaxCipherBufferSize)
                {
                    rentedBuffer = ArrayPool<byte>.Shared.Rent(plaintext.Length);
                    ciphertext = rentedBuffer.AsSpan(0, plaintext.Length);
                }
                else
                {
                    temporaryBuffer = new byte[plaintext.Length];
                    ciphertext = temporaryBuffer.AsSpan();
                }

                Span<byte> tag = stackalloc byte[TagLength];
                using var aes = new AesGcm(_sendKey, TagLength);
                aes.Encrypt(nonce, plaintext, ciphertext, tag);

                nonce.CopyTo(result.AsSpan(SequenceLength, NonceLength));
                tag.CopyTo(result.AsSpan(SequenceLength + NonceLength, TagLength));
                ciphertext.CopyTo(result.AsSpan(HeaderLength));

                return result;
            }
            finally
            {
                if (rentedBuffer != null)
                {
                    CryptographicOperations.ZeroMemory(rentedBuffer.AsSpan(0, plaintext.Length));
                    ArrayPool<byte>.Shared.Return(rentedBuffer);
                }

                if (temporaryBuffer != null)
                    CryptographicOperations.ZeroMemory(temporaryBuffer);
            }
        }
    }

    public byte[] Decrypt(ReadOnlySpan<byte> encrypted)
    {
        if (encrypted.Length < HeaderLength)
            throw new ArgumentException("Encrypted packet is shorter than its fixed header.", nameof(encrypted));

        lock (_recvLock)
        {
            var sequence = BinaryPrimitives.ReadUInt64BigEndian(encrypted[..SequenceLength]);
            var nonce = encrypted.Slice(SequenceLength, NonceLength);
            var tag = encrypted.Slice(SequenceLength + NonceLength, TagLength);
            var ciphertext = encrypted[HeaderLength..];

            ValidateNonce(sequence, nonce);
            ValidateSequence(sequence);

            byte[]? rentedBuffer = null;
            byte[]? temporaryBuffer = null;

            try
            {
                Span<byte> plaintextBuffer;
                if (ciphertext.Length > MaxCipherBufferSize)
                {
                    rentedBuffer = ArrayPool<byte>.Shared.Rent(ciphertext.Length);
                    plaintextBuffer = rentedBuffer.AsSpan(0, ciphertext.Length);
                }
                else
                {
                    temporaryBuffer = new byte[ciphertext.Length];
                    plaintextBuffer = temporaryBuffer.AsSpan();
                }

                using var aes = new AesGcm(_recvKey, TagLength);
                aes.Decrypt(nonce, ciphertext, tag, plaintextBuffer);

                var plaintext = plaintextBuffer.ToArray();

                // Do not mutate replay state until GCM has authenticated the packet.
                CommitSequence(sequence);
                return plaintext;
            }
            finally
            {
                if (rentedBuffer != null)
                {
                    CryptographicOperations.ZeroMemory(rentedBuffer.AsSpan(0, ciphertext.Length));
                    ArrayPool<byte>.Shared.Return(rentedBuffer);
                }

                if (temporaryBuffer != null)
                    CryptographicOperations.ZeroMemory(temporaryBuffer);
            }
        }
    }

    private static void ValidateNonce(ulong sequence, ReadOnlySpan<byte> nonce)
    {
        if (BinaryPrimitives.ReadUInt64BigEndian(nonce[..SequenceLength]) != sequence)
            throw new CryptographicException("Packet nonce does not match its sequence number.");

        for (var index = SequenceLength; index < NonceLength; index++)
        {
            if (nonce[index] != 0)
                throw new CryptographicException("Packet nonce has an invalid reserved suffix.");
        }
    }

    private void ValidateSequence(ulong sequence)
    {
        if (!_recvInitialized || sequence > _recvSeqMax)
            return;

        var distance = _recvSeqMax - sequence;
        if (distance >= ReplayWindowSize)
            throw new InvalidOperationException("Replay detected: packet is outside the receive window.");

        var mask = 1UL << (int)distance;
        if ((_replayBitmap & mask) != 0)
            throw new InvalidOperationException("Replay detected: duplicate packet.");
    }

    private void CommitSequence(ulong sequence)
    {
        if (!_recvInitialized)
        {
            _recvSeqMax = sequence;
            _replayBitmap = 1;
            _recvInitialized = true;
            return;
        }

        if (sequence > _recvSeqMax)
        {
            var shift = sequence - _recvSeqMax;
            _replayBitmap = shift >= ReplayWindowSize
                ? 0
                : _replayBitmap << (int)shift;

            _recvSeqMax = sequence;
            _replayBitmap |= 1;
            return;
        }

        var distance = _recvSeqMax - sequence;
        _replayBitmap |= 1UL << (int)distance;
    }

    public static void DeriveKeys(byte[] sharedSecret, out byte[] sendKey, out byte[] recvKey)
    {
        ArgumentNullException.ThrowIfNull(sharedSecret);

        sendKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            sharedSecret,
            32,
            salt: null,
            info: "p2p-vpn-send"u8.ToArray());

        recvKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            sharedSecret,
            32,
            salt: null,
            info: "p2p-vpn-recv"u8.ToArray());
    }

    public static CipherSession FromSharedSecret(byte[] sharedSecret, bool initiator)
    {
        DeriveKeys(sharedSecret, out var key1, out var key2);
        return initiator
            ? new CipherSession(key1, key2)
            : new CipherSession(key2, key1);
    }
}
