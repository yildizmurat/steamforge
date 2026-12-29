using System.Text;
using Android.Content;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using SteamForge.Core.Storage;

namespace SteamForge.Android;

public sealed class SharedPrefsKeyValueStorage(ISharedPreferences prefs) : IKeyValueStorage
{
    public string? GetString(string key) => prefs.GetString(key, null);

    public void PutString(string key, string value)
    {
        using var editor = prefs.Edit();
        editor?.PutString(key, value);
        editor?.Apply();
    }

    public void Remove(string key)
    {
        using var editor = prefs.Edit();
        editor?.Remove(key);
        editor?.Apply();
    }

    public IReadOnlyCollection<string> Keys => prefs.All?.Keys.ToArray() ?? [];
}

/// <summary>
/// Hardware-backed AndroidKeyStore AES-256-GCM cipher preserving the original `steam_idler_session_aes256_gcm`
/// key alias so existing Android installations upgrade smoothly.
/// </summary>
public sealed class AndroidKeyStoreCipher(string keyAlias = "steam_idler_session_aes256_gcm") : IValueCipher
{
    private const string Provider = "AndroidKeyStore";
    private const string Transformation = "AES/GCM/NoPadding";
    private readonly object _gate = new();

    public string Encrypt(string plaintext)
    {
        lock (_gate)
        {
            try
            {
                return EncryptWith(GetOrCreateKey(), plaintext);
            }
            catch
            {
                // The keystore can fail for a moment. Deleting the key makes everything saved so far unreadable, so try once more first.
                Thread.Sleep(250);
                try { return EncryptWith(GetOrCreateKey(), plaintext); }
                catch { }
                try
                {
                    var ks = KeyStore.GetInstance(Provider)!;
                    ks.Load(null);
                    if (ks.ContainsAlias(keyAlias)) ks.DeleteEntry(keyAlias);
                }
                catch { }
                return EncryptWith(CreateKey(), plaintext);
            }
        }
    }

    public string? Decrypt(string ciphertext)
    {
        lock (_gate)
        {
            try
            {
                var payload = Convert.FromBase64String(ciphertext);
                if (payload.Length < 2) return null;
                var ivLen = payload[0];
                if (ivLen < 12 || payload.Length <= 1 + ivLen) return null;

                var iv = new byte[ivLen];
                var data = new byte[payload.Length - 1 - ivLen];
                Buffer.BlockCopy(payload, 1, iv, 0, ivLen);
                Buffer.BlockCopy(payload, 1 + ivLen, data, 0, data.Length);

                var key = GetExistingKey();
                if (key is null) return null;
                var cipher = Cipher.GetInstance(Transformation)!;
                cipher.Init(CipherMode.DecryptMode, key, new GCMParameterSpec(128, iv));
                var plain = cipher.DoFinal(data);
                return plain is null ? null : Encoding.UTF8.GetString(plain);
            }
            catch
            {
                return null;
            }
        }
    }

    private static string EncryptWith(ISecretKey key, string plaintext)
    {
        var cipher = Cipher.GetInstance(Transformation)!;
        cipher.Init(CipherMode.EncryptMode, key);
        var iv = cipher.GetIV()!;
        var encrypted = cipher.DoFinal(Encoding.UTF8.GetBytes(plaintext))!;
        var payload = new byte[1 + iv.Length + encrypted.Length];
        payload[0] = (byte)iv.Length;
        Buffer.BlockCopy(iv, 0, payload, 1, iv.Length);
        Buffer.BlockCopy(encrypted, 0, payload, 1 + iv.Length, encrypted.Length);
        return Convert.ToBase64String(payload);
    }

    private ISecretKey? GetExistingKey()
    {
        var ks = KeyStore.GetInstance(Provider)!;
        ks.Load(null);
        return (ks.GetEntry(keyAlias, null) as KeyStore.SecretKeyEntry)?.SecretKey;
    }

    private ISecretKey GetOrCreateKey() => GetExistingKey() ?? CreateKey();

    private ISecretKey CreateKey()
    {
        var gen = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Provider)!;
        var spec = new KeyGenParameterSpec.Builder(keyAlias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
            .SetKeySize(256)
            .Build();
        gen.Init(spec);
        return gen.GenerateKey()!;
    }
}
