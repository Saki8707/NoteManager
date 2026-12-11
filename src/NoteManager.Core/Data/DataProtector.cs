using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace NoteManager.Core.Data;

/// <summary>
/// AES-256-GCM šifrovanje osetljivih podataka. Ključ se generiše nasumično i čuva u fajlu
/// zaštićenom Windows DPAPI-jem (CurrentUser) — samo isti Windows korisnik može da ga otvori.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DataProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("NoteManager.v1.key");
    private const byte Version = 1;
    private readonly byte[] _key;
    private readonly byte[] _indexKey;

    private DataProtector(byte[] key)
    {
        _key = key;
        _indexKey = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes("inc-index"));
    }

    public static DataProtector LoadOrCreate(string keyPath)
    {
        if (File.Exists(keyPath))
        {
            var protectedKey = File.ReadAllBytes(keyPath);
            var key = ProtectedData.Unprotect(protectedKey, Entropy, DataProtectionScope.CurrentUser);
            if (key.Length != 32) throw new CryptographicException("Neispravan ključ.");
            return new DataProtector(key);
        }
        var newKey = RandomNumberGenerator.GetBytes(32);
        var prot = ProtectedData.Protect(newKey, Entropy, DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(Path.GetDirectoryName(keyPath)!);
        var tmp = keyPath + ".tmp";
        File.WriteAllBytes(tmp, prot);
        File.Move(tmp, keyPath, overwrite: false);
        return new DataProtector(newKey);
    }

    public byte[] Encrypt(string plaintext)
    {
        var data = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var cipher = new byte[data.Length];
        using (var aes = new AesGcm(_key, 16)) aes.Encrypt(nonce, data, cipher, tag);
        CryptographicOperations.ZeroMemory(data);
        var result = new byte[1 + 12 + 16 + cipher.Length];
        result[0] = Version;
        nonce.CopyTo(result, 1);
        tag.CopyTo(result, 13);
        cipher.CopyTo(result, 29);
        return result;
    }

    public string Decrypt(byte[] blob)
    {
        if (blob.Length < 29 || blob[0] != Version) throw new CryptographicException("Nepoznat format šifrovanih podataka.");
        var nonce = blob.AsSpan(1, 12);
        var tag = blob.AsSpan(13, 16);
        var cipher = blob.AsSpan(29);
        var plain = new byte[cipher.Length];
        using (var aes = new AesGcm(_key, 16)) aes.Decrypt(nonce, cipher, tag, plain);
        var s = Encoding.UTF8.GetString(plain);
        CryptographicOperations.ZeroMemory(plain);
        return s;
    }

    /// <summary>Ključni hash (HMAC) normalizovanog INC broja — za pretragu duplikata bez čuvanja INC-a u čitljivom obliku.</summary>
    public string IndexHash(string normalizedInc) =>
        Convert.ToHexString(HMACSHA256.HashData(_indexKey, Encoding.UTF8.GetBytes(normalizedInc)));
}
