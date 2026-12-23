using System.Runtime.Versioning;
using System.Security.Cryptography;
using Webignite.Core.Mac;

namespace Webignite.Data;

/// <summary>
/// Locks bytes to the person signed in to the Mac, as DPAPI does on Windows. The key that does it is the only thing
/// Ignis keeps in the Keychain ("Webignite Desktop"), so the Mac has one entry to ask about, not one per password.
/// </summary>
[SupportedOSPlatform("macos")]
public static class MacLock
{
    private const string Service = "Webignite Desktop";
    private const string Account = "Key";
    private static readonly Lock Gate = new();
    private static byte[]? known;

    public static byte[] Protect(byte[] plain, string context) => new Vault(Key(make: true)).Encrypt(plain, context);

    /// <summary>Never makes a key: what is locked was locked with one, so a new one could only hide that it is gone.</summary>
    public static byte[] Unprotect(byte[] stored, string context) => new Vault(Key(make: false)).Decrypt(stored, context);

    // Asked for once each start: the Mac may put a question to the person each time.
    private static byte[] Key(bool make)
    {
        lock (Gate)
        {
            if (known is not null)
                return known;
            var key = Keychain.Read(Service, Account);
            if (key is null && make)
            {
                var made = RandomNumberGenerator.GetBytes(32);
                key = Keychain.Add(Service, Account, made) ? made : Keychain.Read(Service, Account);
            }
            return known = key ?? throw new MacKeyMissingException();
        }
    }
}

/// <summary>There is locked data on the Mac, but its key is not in the Keychain.</summary>
public sealed class MacKeyMissingException() : InvalidOperationException(
    "Ignis's data is on this Mac, but the key that unlocks it (\"Webignite Desktop\" in Keychain Access) is missing. " +
    "Nothing was changed. Restore your latest backup, which carries its own key.");
