using System;
using System.Security.Cryptography;

namespace P2PVPN.Encryption.Implementation
{
    /// <summary>
    /// Encryption provider implementation using modern cryptographic algorithms
    /// Uses RSA for asymmetric encryption and AES-GCM for symmetric encryption
    /// </summary>
    public class CryptoProvider : IEncryptionProvider
    {
        private const int KeySize = 2048;
        private const int AesKeySize = 32; // 256 bits
        private const int GcmNonceSize = 12; // 96 bits
        private const int GcmTagSize = 16; // 128 bits

        public (byte[] publicKey, byte[] privateKey) GenerateKeyPair()
        {
            using (var rsa = RSA.Create(KeySize))
            {
                var publicKey = rsa.ExportSubjectPublicKeyInfo();
                var privateKey = rsa.ExportPkcs8PrivateKey();
                return (publicKey, privateKey);
            }
        }

        public byte[] Encrypt(byte[] data, byte[] publicKey)
        {
            using (var rsa = RSA.Create())
            {
                rsa.ImportSubjectPublicKeyInfo(publicKey, out _);
                return rsa.Encrypt(data, RSAEncryptionPadding.OaepSHA256);
            }
        }

        public byte[] Decrypt(byte[] encryptedData, byte[] privateKey)
        {
            using (var rsa = RSA.Create())
            {
                rsa.ImportPkcs8PrivateKey(privateKey, out _);
                return rsa.Decrypt(encryptedData, RSAEncryptionPadding.OaepSHA256);
            }
        }

        public byte[] DeriveSessionKey(byte[] sharedSecret, byte[] salt)
        {
            using (var hkdf = new HkdfSha256(sharedSecret, salt))
            {
                return hkdf.GetBytes(AesKeySize);
            }
        }

        public (byte[] ciphertext, byte[] iv, byte[] tag) EncryptSymmetric(byte[] data, byte[] key)
        {
            var nonce = new byte[GcmNonceSize];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(nonce);
            }

            using (var aes = new AesGcm(key))
            {
                var ciphertext = new byte[data.Length];
                var tag = new byte[GcmTagSize];

                aes.Encrypt(nonce, data, ciphertext, tag);

                return (ciphertext, nonce, tag);
            }
        }

        public byte[] DecryptSymmetric(byte[] ciphertext, byte[] key, byte[] iv, byte[] tag)
        {
            using (var aes = new AesGcm(key))
            {
                var plaintext = new byte[ciphertext.Length];
                aes.Decrypt(iv, ciphertext, tag, plaintext);
                return plaintext;
            }
        }

        public byte[] Sign(byte[] data, byte[] privateKey)
        {
            using (var rsa = RSA.Create())
            {
                rsa.ImportPkcs8PrivateKey(privateKey, out _);
                return rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
        }

        public bool VerifySignature(byte[] data, byte[] signature, byte[] publicKey)
        {
            using (var rsa = RSA.Create())
            {
                rsa.ImportSubjectPublicKeyInfo(publicKey, out _);
                return rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
        }
    }

    /// <summary>
    /// HKDF-SHA256 key derivation function
    /// </summary>
    internal class HkdfSha256 : IDisposable
    {
        private readonly byte[] _prk; // Pseudorandom key

        public HkdfSha256(byte[] ikm, byte[] salt)
        {
            // Extract step
            if (salt == null || salt.Length == 0)
                salt = new byte[32]; // Use hash length as default

            using (var hmac = new HMACSHA256(salt))
            {
                _prk = hmac.ComputeHash(ikm);
            }
        }

        public byte[] GetBytes(int length)
        {
            // Expand step
            var result = new byte[length];
            var t = new byte[0];
            int iterations = (length + 31) / 32; // Round up to nearest multiple of 32

            for (int i = 0; i < iterations; i++)
            {
                using (var hmac = new HMACSHA256(_prk))
                {
                    var input = new byte[t.Length + 1];
                    if (t.Length > 0)
                        Array.Copy(t, input, t.Length);
                    input[input.Length - 1] = (byte)(i + 1);

                    t = hmac.ComputeHash(input);
                    Array.Copy(t, 0, result, i * 32, Math.Min(32, result.Length - i * 32));
                }
            }

            return result;
        }

        public void Dispose()
        {
            // No unmanaged resources
        }
    }
}
