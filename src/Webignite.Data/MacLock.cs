using System.Runtime.Versioning;
using System.Security.Cryptography;
using Webignite.Core.Mac;

namespace Webignite.Data;

/// <summary>
/// Locks bytes to the person signed in to the Mac, as DPAPI does on Windows. The key that does it is the only thing
/// Ignis keeps in the Keychain ("Webignite Desktop"). Where it is kept, and why: <see cref="MacKey"/>.
/// </summary>
[SupportedOSPlatform("macos")]
public static class MacLock
{
    private const string Service = "Webignite Desktop";

    /// <summary>The entry the Mac's own program makes, which opens without a question.</summary>
    public const string Account = "Key 2";

    /// <summary>The entry Ignis made itself up to January 2027, which the Mac asks about after every update.</summary>
    public const string OldAccount = "Key";

    private static readonly Lock Gate = new();
    private static readonly KeychainTool Tool = new();
    private static byte[]? known;

    public static byte[] Protect(byte[] plain, string context) => new Vault(Key(make: true)).Encrypt(plain, context);

    /// <summary>Never makes a key: what is locked was locked with one, so a new one could only hide that it is gone.</summary>
    public static byte[] Unprotect(byte[] stored, string context) => new Vault(Key(make: false)).Decrypt(stored, context);

    // Looked up once each start.
    private static byte[] Key(bool make)
    {
        lock (Gate)
        {
            return known ??= new MacKey(
                () => Tool.Read(Service, Account), key => Tool.Add(Service, Account, key),
                () => Keychain.Read(Service, OldAccount), key => Keychain.Add(Service, OldAccount, key)).Find(make)
                ?? throw new MacKeyMissingException();
        }
    }
}

/// <summary>
/// Finds the Mac's one key, or makes it. It is kept through the Mac's own program (<see cref="KeychainTool"/>), which
/// asks nothing. A key from before that is taken over the first time, with one last question, and its old entry left
/// alone. Should that program not work on some Mac, the key stays with Ignis's own entry as before.
/// </summary>
internal sealed class MacKey(Func<byte[]?> read, Func<byte[], bool> add, Func<byte[]?> readOld, Func<byte[], bool> addOld)
{
    public byte[]? Find(bool make)
    {
        KeychainException? trouble = null;
        try
        {
            if (read() is { } kept)
                return kept;
        }
        catch (KeychainException e)
        {
            trouble = e;
        }
        if (readOld() is { } old)
            return trouble is null ? TakeOver(old) ?? old : old;
        // There may be a key that just can't be read now. Another one beside it would lock that data away for good.
        if (trouble is not null)
            throw trouble;
        if (!make)
            return null;
        var made = RandomNumberGenerator.GetBytes(32);
        return TakeOver(made) ?? (addOld(made) ? made : readOld());
    }

    // The key as it can be read back, which is another one if a second program made it first; null when it can't be kept there.
    private byte[]? TakeOver(byte[] key)
    {
        try
        {
            add(key);
            return read();
        }
        catch (KeychainException)
        {
            return null;
        }
    }
}

/// <summary>There is locked data on the Mac, but its key is not in the Keychain.</summary>
public sealed class MacKeyMissingException() : DataLockedException(
    "Ignis's data is on this Mac, but the key that unlocks it (\"Webignite Desktop\" in Keychain Access) is missing. " +
    "Nothing was changed. Restore your latest backup, which carries its own key.");
