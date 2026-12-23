using System.Runtime.Versioning;
using System.Text.Json;

namespace Webignite.Data;

/// <summary>
/// Passwords and sign-ins in one small locked file, for a Mac. The app and the connector both use it, so each change
/// is made on the file as it is now, one program at a time.
/// </summary>
public sealed class LockedSecretStore(string path, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect) : ISecretStore
{
    private const string Context = "secrets";
    private readonly Lock gate = new();

    /// <summary>The file beside the real data, whether or not the demo is on, as Credential Manager is on Windows.</summary>
    [SupportedOSPlatform("macos")]
    public static LockedSecretStore OnThisMac() => new(Path.Combine(DataPaths.Home(), "secrets.bin"),
        plain => MacLock.Protect(plain, Context), stored => MacLock.Unprotect(stored, Context));

    public string? Read(string name) => All().GetValueOrDefault(name);

    public void Write(string name, string secret) => Change(all => all[name] = secret);

    public void Delete(string name) => Change(all => all.Remove(name));

    private Dictionary<string, string> All()
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(unprotect(File.ReadAllBytes(path))) ?? [];
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }
    }

    private void Change(Action<Dictionary<string, string>> change)
    {
        lock (gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var turn = WaitForTurn();
            var all = All();
            change(all);
            // Written beside it and swapped in, so a reader sees the old file or the new one, never half of one.
            var next = path + ".new";
            File.WriteAllBytes(next, protect(JsonSerializer.SerializeToUtf8Bytes(all)));
            File.Move(next, path, overwrite: true);
        }
    }

    private FileStream WaitForTurn()
    {
        for (var tries = 0; ; tries++)
        {
            try
            {
                return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (tries < 100)
            {
                Thread.Sleep(50);
            }
        }
    }
}

/// <summary>Where this computer keeps passwords and sign-ins.</summary>
public static class SecretStores
{
    /// <summary>Credential Manager on Windows, a file locked by the Keychain on a Mac, memory only elsewhere (tests and screenshots).</summary>
    public static ISecretStore ForThisComputer() =>
        OperatingSystem.IsWindows() ? new WindowsSecretStore()
        : OperatingSystem.IsMacOS() ? LockedSecretStore.OnThisMac()
        : new MemorySecretStore();
}
