using System.Text.Json;
using Webignite.Data;

namespace Webignite.Phone.Android;

/// <summary>Mailbox passwords on the phone: one small file, locked by the phone's key store (<see cref="KeyStoreLock"/>).</summary>
internal sealed class AndroidSecretStore(string folder) : ISecretStore
{
    // Shared by every copy: the look for mail in the background has a store of its own over the same file, and each
    // write reads and writes the whole of it.
    private static readonly Lock gate = new();
    private string FilePath => Path.Combine(folder, "secrets.bin");

    // Unlocked once and kept for as long as the app runs: the phone's key store takes its time over every unlock, and
    // Ignis asks whether it is signed in on nearly every tap. Read again when the file has changed since.
    private static (string Path, DateTime Written, Dictionary<string, string> All)? kept;

    public string? Read(string name)
    {
        lock (gate)
            return All().GetValueOrDefault(name);
    }

    public void Write(string name, string secret)
    {
        lock (gate)
        {
            var all = new Dictionary<string, string>(All()) { [name] = secret };
            Save(all);
        }
    }

    public void Delete(string name)
    {
        lock (gate)
        {
            var all = new Dictionary<string, string>(All());
            if (all.Remove(name))
                Save(all);
        }
    }

    private Dictionary<string, string> All()
    {
        if (!File.Exists(FilePath))
            return [];
        var written = File.GetLastWriteTimeUtc(FilePath);
        if (kept is { } have && have.Path == FilePath && have.Written == written)
            return have.All;
        var all = JsonSerializer.Deserialize<Dictionary<string, string>>(KeyStoreLock.Unlock(File.ReadAllBytes(FilePath))) ?? [];
        kept = (FilePath, written, all);
        return all;
    }

    private void Save(Dictionary<string, string> all)
    {
        Directory.CreateDirectory(folder);
        var temporary = FilePath + ".new";
        File.WriteAllBytes(temporary, KeyStoreLock.Lock(JsonSerializer.SerializeToUtf8Bytes(all)));
        File.Move(temporary, FilePath, overwrite: true);
        kept = (FilePath, File.GetLastWriteTimeUtc(FilePath), all);
    }
}
