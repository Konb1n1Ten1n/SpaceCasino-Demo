using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

public static class SaveEncryption
{
    private static readonly byte[] EncryptionKey = DeriveKey(
        "SpaceCasinoDorurinDorurinFeverKimerahen",
        new byte[] { 0x53, 0x70, 0x61, 0x63, 0x65, 0x43, 0x61, 0x73, 0x69, 0x6E, 0x6F, 0x50, 0x61, 0x72, 0x61, 0x73 }
    );

    private static readonly byte[] HmacKey = DeriveKey(
        "PGS_HmacIntegrity_SpaceCasino_K1m3r4h3n",
        new byte[] { 0x50, 0x47, 0x53, 0x5F, 0x48, 0x4D, 0x41, 0x43, 0x5F, 0x53, 0x61, 0x6C, 0x74, 0x5F, 0x56, 0x31 }
    );

    private const string ObfuscationSalt = "_ParasiteGameStudio";
    private const int HmacSize = 32;

    private static byte[] DeriveKey(string passphrase, byte[] salt)
    {
        using (var pbkdf2 = new Rfc2898DeriveBytes(
            Encoding.UTF8.GetBytes(passphrase),
            salt,
            iterations: 10000,
            HashAlgorithmName.SHA256))
        {
            return pbkdf2.GetBytes(32);
        }
    }

    public static byte[] CompressEncryptSign(byte[] plainData)
    {
        byte[] compressed = GZipCompress(plainData);
        byte[] encrypted = AesEncrypt(compressed);
        byte[] signed = AppendHmac(encrypted);
        return signed;
    }

    public static byte[] VerifyDecryptDecompress(byte[] secureData)
    {
        byte[] encrypted = VerifyAndStripHmac(secureData);
        byte[] compressed = AesDecrypt(encrypted);
        byte[] plain = GZipDecompress(compressed);
        return plain;
    }

    public static byte[] Encrypt(byte[] data)
    {
        return AesEncrypt(data);
    }

    public static byte[] Decrypt(byte[] encryptedData)
    {
        return AesDecrypt(encryptedData);
    }

    public static string ObfuscateFilename(string slotName)
    {
        return ComputeMd5Hex(slotName + ObfuscationSalt) + ".dat";
    }

    public static string ObfuscateFolderName(string folderKey)
    {
        return ComputeMd5Hex(folderKey + ObfuscationSalt);
    }

    private static byte[] AesEncrypt(byte[] data)
    {
        using (Aes aes = Aes.Create())
        {
            aes.Key = EncryptionKey;
            aes.GenerateIV();

            using (MemoryStream ms = new MemoryStream())
            {
                ms.Write(aes.IV, 0, aes.IV.Length);

                using (CryptoStream cs = new CryptoStream(ms, aes.CreateEncryptor(), CryptoStreamMode.Write))
                {
                    cs.Write(data, 0, data.Length);
                    cs.FlushFinalBlock();
                }

                return ms.ToArray();
            }
        }
    }

    private static byte[] AesDecrypt(byte[] encryptedData)
    {
        using (Aes aes = Aes.Create())
        {
            aes.Key = EncryptionKey;

            byte[] iv = new byte[aes.BlockSize / 8];
            Array.Copy(encryptedData, 0, iv, 0, iv.Length);
            aes.IV = iv;

            using (MemoryStream ms = new MemoryStream())
            {
                using (CryptoStream cs = new CryptoStream(ms, aes.CreateDecryptor(), CryptoStreamMode.Write))
                {
                    cs.Write(encryptedData, iv.Length, encryptedData.Length - iv.Length);
                    cs.FlushFinalBlock();
                }

                return ms.ToArray();
            }
        }
    }

    private static byte[] AppendHmac(byte[] data)
    {
        using (HMACSHA256 hmac = new HMACSHA256(HmacKey))
        {
            byte[] hash = hmac.ComputeHash(data);
            byte[] result = new byte[HmacSize + data.Length];
            Array.Copy(hash, 0, result, 0, HmacSize);
            Array.Copy(data, 0, result, HmacSize, data.Length);
            return result;
        }
    }

    private static byte[] VerifyAndStripHmac(byte[] signedData)
    {
        if (signedData.Length <= HmacSize)
            throw new InvalidDataException("Data too short to contain HMAC signature.");

        byte[] storedHmac = new byte[HmacSize];
        Array.Copy(signedData, 0, storedHmac, 0, HmacSize);

        byte[] payload = new byte[signedData.Length - HmacSize];
        Array.Copy(signedData, HmacSize, payload, 0, payload.Length);

        using (HMACSHA256 hmac = new HMACSHA256(HmacKey))
        {
            byte[] computedHmac = hmac.ComputeHash(payload);

            if (!CryptographicEquals(storedHmac, computedHmac))
                throw new InvalidDataException("HMAC verification failed.");
        }

        return payload;
    }

    private static bool CryptographicEquals(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        int diff = 0;
        for (int i = 0; i < a.Length; i++)
        {
            diff |= a[i] ^ b[i];
        }
        return diff == 0;
    }

    private static byte[] GZipCompress(byte[] data)
    {
        using (MemoryStream ms = new MemoryStream())
        {
            using (GZipStream gz = new GZipStream(ms, CompressionMode.Compress, leaveOpen: true))
            {
                gz.Write(data, 0, data.Length);
            }
            return ms.ToArray();
        }
    }

    private static byte[] GZipDecompress(byte[] data)
    {
        using (MemoryStream input = new MemoryStream(data))
        using (GZipStream gz = new GZipStream(input, CompressionMode.Decompress))
        using (MemoryStream output = new MemoryStream())
        {
            gz.CopyTo(output);
            return output.ToArray();
        }
    }

    private static string ComputeMd5Hex(string input)
    {
        using (MD5 md5 = MD5.Create())
        {
            byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes(input));
            StringBuilder sb = new StringBuilder(32);
            foreach (byte b in hash)
            {
                sb.Append(b.ToString("x2"));
            }
            return sb.ToString();
        }
    }
}
