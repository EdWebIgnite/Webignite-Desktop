using System.Globalization;

namespace Webignite.Data;

/// <summary>The data is there but can't be opened on this PC: its key is missing, Windows or the data refuses it, or the file is damaged.</summary>
public class DataLockedException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

/// <summary>The way out when the data can't be unlocked: it is put aside, whole, so Ignis can start and restore a backup.</summary>
public static class LockedData
{
    /// <summary>
    /// Moves the database and its key into a folder of their own inside the data folder, and returns that folder.
    /// Nothing is deleted. If one of the files can't be moved, those already moved go back and it throws. On a Mac the
    /// file with the passwords goes along when it can't be opened either, or Ignis would stop at that one next.
    /// </summary>
    public static string PutAside(string root, DateTimeOffset now, bool withPasswords = false)
    {
        var aside = Path.Combine(root, "locked-" + now.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(aside);
        var moved = new List<(string From, string To)>();
        try
        {
            string[] names = ["webignite.db", "webignite.db-wal", "webignite.db-shm", "vault.key"];
            foreach (var name in withPasswords ? [.. names, LockedSecretStore.FileName] : names)
            {
                var from = Path.Combine(root, name);
                if (!File.Exists(from))
                    continue;
                var to = Path.Combine(aside, name);
                File.Move(from, to);
                moved.Add((from, to));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreach (var (from, to) in moved)
                File.Move(to, from);
            Directory.Delete(aside);
            throw;
        }
        return aside;
    }
}
