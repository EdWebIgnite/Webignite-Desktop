using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace Webignite.Data;

/// <summary>
/// Where the database key comes from. On Windows it is a random key kept in a file that only the
/// signed-in Windows user can unlock (DPAPI); on a Mac the same file is locked through the Keychain
/// (<see cref="MacLock"/>). WEBIGNITE_VAULT_KEY (base64, 32 bytes) overrides it,
/// for tests and for moving to another machine.
/// </summary>
public static class VaultKey
{
    public const string EnvironmentVariable = "WEBIGNITE_VAULT_KEY";
    private const string MacContext = "vault";
    private static readonly byte[] Entropy = "Webignite Desktop vault v1"u8.ToArray();

    public static byte[] Load(string dataDirectory)
    {
        if (Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 } fromEnvironment)
        {
            var key = Convert.FromBase64String(fromEnvironment);
            return key.Length == 32 ? key : throw new InvalidOperationException($"{EnvironmentVariable} must be 32 bytes, base64 encoded.");
        }
        if (!CanLock)
            throw new PlatformNotSupportedException($"Set {EnvironmentVariable} to run outside Windows and macOS.");
        return LoadOrCreate(Path.Combine(dataDirectory, "vault.key"), Path.Combine(dataDirectory, "webignite.db"), Protect, Unprotect);
    }

    /// <summary>Whether this computer can lock a key to the signed-in person. Linux, where tests run, can't.</summary>
    [SupportedOSPlatformGuard("windows")]
    [SupportedOSPlatformGuard("macos")]
    public static bool CanLock => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>Replaces the key, e.g. after restoring a backup. Tests pass their own.</summary>
    [SupportedOSPlatform("windows")]
    [SupportedOSPlatform("macos")]
    public static void Save(string dataDirectory, byte[] key)
    {
        if (key.Length != 32)
            throw new ArgumentException("The vault key must be 32 bytes.", nameof(key));
        var path = Path.Combine(dataDirectory, "vault.key");
        Directory.CreateDirectory(dataDirectory);
        File.WriteAllBytes(path, Protect(key));
    }

    /// <summary>Locks a key to the signed-in person, e.g. a restored key waiting for the next start.</summary>
    [SupportedOSPlatform("windows")]
    [SupportedOSPlatform("macos")]
    public static byte[] Protect(byte[] key) => OperatingSystem.IsMacOS()
        ? MacLock.Protect(key, MacContext)
        : ProtectedData.Protect(key, Entropy, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    [SupportedOSPlatform("macos")]
    public static byte[] Unprotect(byte[] stored) => OperatingSystem.IsMacOS()
        ? MacLock.Unprotect(stored, MacContext)
        : ProtectedData.Unprotect(stored, Entropy, DataProtectionScope.CurrentUser);

    /// <summary>
    /// Reads the key file, or makes a key the very first time. A database without its key file is never given a
    /// new key: every record in it would become unreadable and new ones would be written with a second key. That
    /// stops with <see cref="VaultKeyMissingException"/> instead. When the app and the connector start together
    /// for the first time, only one makes the key and the other reads it.
    /// </summary>
    internal static byte[] LoadOrCreate(string keyPath, string databasePath, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect)
    {
        if (File.Exists(keyPath))
            return ReadWhenWritten(keyPath, unprotect);
        if (File.Exists(databasePath) && new FileInfo(databasePath).Length > 0)
            throw new VaultKeyMissingException(keyPath);

        var key = RandomNumberGenerator.GetBytes(32);
        Directory.CreateDirectory(Path.GetDirectoryName(keyPath)!);
        // Only one program can create the file (CreateNew fails when it's there), and the key goes in with a
        // single write. The other program waits until it can read the whole key.
        var sealedKey = protect(key);
        try
        {
            using (var file = new FileStream(keyPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(sealedKey);
                file.Flush(flushToDisk: true);
            }
            return key;
        }
        catch (IOException) when (File.Exists(keyPath))
        {
            return ReadWhenWritten(keyPath, unprotect);
        }
    }

    // Reads the key, waiting up to two seconds when the other program has just made the file and is still
    // writing it. A key that still can't be read after that is reported as it is, not hidden.
    private static byte[] ReadWhenWritten(string keyPath, Func<byte[], byte[]> unprotect)
    {
        for (var tries = 0; ; tries++)
        {
            try
            {
                var stored = File.ReadAllBytes(keyPath);
                if (stored.Length > 0 || tries >= 40)
                    return unprotect(stored);
            }
            catch (Exception e) when ((e is IOException or CryptographicException) && tries < 40)
            {
                // Still being written.
            }
            Thread.Sleep(50);
        }
    }
}

/// <summary>The database is there but the key that unlocks it is not.</summary>
public sealed class VaultKeyMissingException(string keyPath) : InvalidOperationException(
    $"Webignite's data is on this PC, but the key that unlocks it ({keyPath}) is missing. " +
    "Nothing was changed. Restore your latest backup, which carries the key, or put the key file back.")
{
    public string KeyPath { get; } = keyPath;
}
