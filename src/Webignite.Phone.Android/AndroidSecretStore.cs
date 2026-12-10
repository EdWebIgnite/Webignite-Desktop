using System.Text.Json;
using Webignite.Data;

namespace Webignite.Phone.Android;

/// <summary>Mailbox passwords on the phone: one small file, locked by the phone's key store (<see cref="KeyStoreLock"/>).</summary>
internal sealed class AndroidSecretStore(string folder) : ISecretStore
{
    private readonly Lock gate = new();
    private string FilePath => Path.Combine(folder, "secrets.bin");

    public string? Read(string name)
    {
        lock (gate)
            return All().GetValueOrDefault(name);
    }

    public void Write(string name, string secret)
    {
        lock (gate)
        {
            var all = All();
            all[name] = secret;
            Save(all);
        }
    }

    public void Delete(string name)
    {
        lock (gate)
        {
            var all = All();
            if (all.Remove(name))
                Save(all);
        }
    }

    private Dictionary<string, string> All() => File.Exists(FilePath)
        ? JsonSerializer.Deserialize<Dictionary<string, string>>(KeyStoreLock.Unlock(File.ReadAllBytes(FilePath))) ?? []
        : [];

    private void Save(Dictionary<string, string> all)
    {
        Directory.CreateDirectory(folder);
        var temporary = FilePath + ".new";
        File.WriteAllBytes(temporary, KeyStoreLock.Lock(JsonSerializer.SerializeToUtf8Bytes(all)));
        File.Move(temporary, FilePath, overwrite: true);
    }
}
