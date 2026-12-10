using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace Webignite.Phone.Android;

/// <summary>
/// Locks bytes with a key the phone's key store keeps and never hands out (AES-GCM), as DPAPI does on the PC. Only
/// Ignis on this phone can unlock what it locks; a copy of the files on another phone opens nothing.
/// </summary>
internal static class KeyStoreLock
{
    private const string Store = "AndroidKeyStore";
    private const string Alias = "ignis-vault";
    private const string Transformation = "AES/GCM/NoPadding";

    public static byte[] Lock(byte[] plain)
    {
        using var cipher = Cipher.GetInstance(Transformation)!;
        cipher.Init(CipherMode.EncryptMode, Key());
        var iv = cipher.GetIV()!;
        var locked = cipher.DoFinal(plain)!;
        return [(byte)iv.Length, .. iv, .. locked];
    }

    public static byte[] Unlock(byte[] locked)
    {
        var ivLength = locked[0];
        using var cipher = Cipher.GetInstance(Transformation)!;
        using var spec = new GCMParameterSpec(128, locked[1..(1 + ivLength)]);
        cipher.Init(CipherMode.DecryptMode, Key(), spec);
        return cipher.DoFinal(locked[(1 + ivLength)..])!;
    }

    private static IKey Key()
    {
        using var store = KeyStore.GetInstance(Store)!;
        store.Load(null);
        if (store.GetKey(Alias, null) is { } existing)
            return existing;
        using var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Store)!;
        using var spec = new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)!
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
            .SetKeySize(256)!
            .Build();
        generator.Init(spec);
        return generator.GenerateKey()!;
    }
}
