using System;
using System.IO;
using System.Security.Cryptography;

namespace Wyvern
{
    // Offline portability requires the loader to carry the build secret. This deters
    // casual extraction only. Each package and each encrypted file use fresh randomness.
    public static class WyvernVault
    {
        public static byte[] Open(byte[] data)
        {
            using (var stream = typeof(WyvernVault).Assembly.GetManifestResourceStream("Wyvern.BuildSeed"))
            {
                if (stream == null || stream.Length != 32) throw new InvalidDataException("Missing Wyvern build seed.");
                using (var reader = new BinaryReader(stream))
                {
                    var seed = reader.ReadBytes(32);
                    try { return Decode(data, seed); }
                    finally { Array.Clear(seed, 0, seed.Length); }
                }
            }
        }

        // WYP2 | 32-byte salt | IV | AES-256-CBC ciphertext | HMAC-SHA256
        public static byte[] Decode(byte[] data, byte[] seed)
        {
            if (data.Length < 100 || (data.Length - 84) % 16 != 0 ||
                BitConverter.ToUInt32(data, 0) != 0x32505957 || seed.Length != 32)
                throw new CryptographicException("Invalid Wyvern package.");
            const int n = 32;
            byte[] keys;
            using (var derive = new HMACSHA512(seed))
                keys = derive.ComputeHash(data, 4, n);
            var key = new byte[32];
            try
            {
                Buffer.BlockCopy(keys, 32, key, 0, 32);
                using (var mac = new HMACSHA256(key))
                {
                    var tag = mac.ComputeHash(data, 0, data.Length - 32);
                    int diff = 0;
                    for (int i = 0; i < 32; i++) diff |= tag[i] ^ data[data.Length - 32 + i];
                    if (diff != 0) throw new CryptographicException("Wyvern asset authentication failed.");
                }
                Buffer.BlockCopy(keys, 0, key, 0, 32);
                var iv = new byte[16];
                Buffer.BlockCopy(data, 4 + n, iv, 0, 16);
                using (var aes = Aes.Create())
                using (var decoder = aes.CreateDecryptor(key, iv))
                    return decoder.TransformFinalBlock(data, 20 + n, data.Length - 52 - n);
            }
            finally { Array.Clear(keys, 0, 64); Array.Clear(key, 0, 32); }
        }
    }
}