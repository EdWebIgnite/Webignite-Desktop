using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Globalization;
using System.IO.Compression;
using System.IO.Pipes;
using System.Text.Json;
using Webignite.Core.Backups;

namespace Webignite.Data;

/// <summary>
/// Makes and restores encrypted backups. A backup holds a copy of the database and the key that unlocks it, and the
/// files Ignis keeps beside it (<see cref="FileFolders"/>), all sealed with the backup password, so it can be restored
/// on a new PC. Mailbox passwords and the Xero sign-in stay in Credential Manager and are not in the backup.
/// </summary>
public static class Backups
{
    public const string PendingFolder = "restore-pending";
    private const string DatabaseEntry = "webignite.db";
    private const string KeyEntry = "vault.key";
    private const string InfoEntry = "info.json";
    private const string FilesEntry = "files/";
    private const string FilesFolder = "files";

    /// <summary>
    /// The folders beside the database that hold the only copy of something: receipts and supplier bills, card
    /// statements, and files on tasks. Chat files are in the database itself; the rest (logs, the browser's own data,
    /// PDFs on their way out) is made again when needed.
    /// </summary>
    public static IReadOnlyList<string> FileFolders { get; } = ["receipts", "statements", "attachments"];

    private sealed record Info(DateTimeOffset Made, string? AppVersion);

    /// <summary>A copy of the database taken while it's in use. Safe on a background thread: the store keeps a connection per thread.</summary>
    /// <exception cref="IOException">The copy couldn't be made, such as with no room for it.</exception>
    public static string Snapshot(LocalStore store) => Snapshot(store, Path.GetTempPath());

    internal static string Snapshot(LocalStore store, string temporary)
    {
        var work = Path.Combine(temporary, WorkFolder + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            store.CopyTo(Path.Combine(work, DatabaseEntry));
            return work;
        }
        catch (Exception e)
        {
            Directory.Delete(work, recursive: true);
            if (e is Microsoft.Data.Sqlite.SqliteException problem)
                throw new IOException(CopyProblem(problem.SqliteErrorCode), e);
            throw;
        }
    }

    /// <summary>What the folder holding the copy starts with. One left behind, as Ignis stopped part way, is cleared later.</summary>
    public const string WorkFolder = "webignite-backup-";

    private const int DiskFull = 13;

    /// <summary>Why the copy a backup starts from couldn't be made, in words for Settings.</summary>
    internal static string CopyProblem(int sqliteCode) => sqliteCode == DiskFull
        ? $"There isn't enough free space on {Path.GetPathRoot(Path.GetTempPath())} for the copy a backup is made from. Free some space, then try again."
        : "The copy a backup is made from couldn't be written. Try again; if it keeps failing, restart Ignis.";

    /// <summary>
    /// Seals a snapshot into the backup folder and removes the oldest backups beyond <see cref="BackupRules.Keep"/>.
    /// Safe to run on a background thread. Returns the new file's path. <paramref name="dataRoot"/> is where the
    /// <see cref="FileFolders"/> are; <paramref name="couldNotRead"/> hears of a file another program held shut, which
    /// is left out rather than losing the whole backup over it. <paramref name="pc"/> is this PC's name: another PC's
    /// backups in the same folder are left alone. <paramref name="couldNotRemove"/> hears of an old backup that couldn't
    /// be deleted, which is tried again next time and doesn't undo the new one.
    /// </summary>
    public static string Seal(string snapshot, byte[] vaultKey, string password, string folder, DateTimeOffset now,
        string? appVersion = null, int iterations = BackupCrypto.DefaultIterations, string? dataRoot = null, Action<string, Exception>? couldNotRead = null,
        string? pc = null, Action<string, Exception>? couldNotRemove = null)
    {
        var target = Path.Combine(folder, BackupRules.FileName(now, pc));
        var partial = target + ".partial";
        try
        {
            Directory.CreateDirectory(folder);
            // The zip holds the database and its key, so it never touches the disk unencrypted: it is written
            // into a pipe on one thread and encrypted straight into the backup file on this one.
            using (var pipe = new AnonymousPipeServerStream(PipeDirection.Out))
            using (var reader = new AnonymousPipeClientStream(PipeDirection.In, pipe.ClientSafePipeHandle))
            {
                var writing = Task.Run(() =>
                {
                    try
                    {
                        using var zip = new ZipArchive(pipe, ZipArchiveMode.Create, leaveOpen: true);
                        // The records are encrypted, which doesn't compress, so only a quick pass is worth the time.
                        zip.CreateEntryFromFile(Path.Combine(snapshot, DatabaseEntry), DatabaseEntry, CompressionLevel.Fastest);
                        using (var key = zip.CreateEntry(KeyEntry, CompressionLevel.NoCompression).Open())
                            key.Write(vaultKey);
                        if (dataRoot is not null)
                            AddFiles(zip, dataRoot, couldNotRead);
                        using var info = zip.CreateEntry(InfoEntry).Open();
                        JsonSerializer.Serialize(info, new Info(now, appVersion));
                    }
                    finally
                    {
                        pipe.Dispose(); // ends the stream for the reader, also when writing failed
                    }
                });
                using (var output = File.Create(partial))
                    BackupCrypto.Encrypt(reader, output, password, iterations);
                writing.GetAwaiter().GetResult();
            }
            File.Move(partial, target, overwrite: true);

            foreach (var old in BackupRules.ToRemove(BackupRules.OfThisPc(List(folder), pc)))
            {
                try
                {
                    File.Delete(old.Path);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    couldNotRemove?.Invoke(old.Path, e);
                }
            }
            return target;
        }
        catch
        {
            // Don't leave half a backup behind.
            if (File.Exists(partial))
                File.Delete(partial);
            throw;
        }
        finally
        {
            Directory.Delete(snapshot, recursive: true);
        }
    }

    private static void AddFiles(ZipArchive zip, string dataRoot, Action<string, Exception>? couldNotRead)
    {
        foreach (var name in FileFolders)
        {
            var from = Path.Combine(dataRoot, name);
            if (!Directory.Exists(from))
                continue;
            foreach (var path in Directory.EnumerateFiles(from, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                FileStream file;
                try
                {
                    file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    couldNotRead?.Invoke(path, e);
                    continue;
                }
                // Mostly PDFs and photos, which are as small as they get already.
                using (file)
                using (var entry = zip.CreateEntry(FilesEntry + Path.GetRelativePath(dataRoot, path).Replace('\\', '/'), CompressionLevel.Fastest).Open())
                    file.CopyTo(entry);
            }
        }
    }

    /// <summary>The app's own backup files in a folder, newest first.</summary>
    public static IReadOnlyList<BackupFile> List(string folder)
    {
        if (!Directory.Exists(folder))
            return [];
        return Directory.EnumerateFiles(folder, "*" + BackupRules.Extension)
            .Select(BackupRules.Of)
            .OfType<BackupFile>()
            .OrderByDescending(f => f.Made)
            .ToList();
    }

    /// <summary>
    /// Unlocks a backup and checks it opens, then leaves it ready in the data folder. Nothing is replaced yet:
    /// <see cref="ApplyPending"/> swaps it in the next time the app starts. Returns when the backup was made.
    /// </summary>
    /// <param name="protectKey">
    /// How the key is kept while it waits for the next start: on Windows, locked to the signed-in user (DPAPI), so a
    /// restore left waiting for days doesn't leave the raw key in a file. Tests pass nothing and keep it as is.
    /// </param>
    public static DateTimeOffset Stage(string backupPath, string password, string dataRoot, Func<byte[], byte[]>? protectKey = null)
    {
        var staging = Path.Combine(dataRoot, PendingFolder + ".tmp");
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        try
        {
            // Unlocked a piece at a time as it is read, never as a file: the zip holds the raw key, which mustn't touch
            // the disk, and the whole of it may be more than fits in memory.
            using var input = File.OpenRead(backupPath);
            using var plain = BackupCrypto.OpenRead(input, password);

            Info info;
            byte[] key;
            using (var zip = new ZipArchive(plain, ZipArchiveMode.Read, leaveOpen: true))
            {
                var database = zip.GetEntry(DatabaseEntry) ?? throw new InvalidDataException("The backup has no database in it.");
                var keyEntry = zip.GetEntry(KeyEntry) ?? throw new InvalidDataException("The backup has no key in it.");
                database.ExtractToFile(Path.Combine(staging, DatabaseEntry));
                using var keyStream = keyEntry.Open();
                using var keyBytes = new MemoryStream();
                keyStream.CopyTo(keyBytes);
                key = keyBytes.ToArray();
                using var infoStream = zip.GetEntry(InfoEntry)?.Open() ?? throw new InvalidDataException("The backup is incomplete.");
                info = JsonSerializer.Deserialize<Info>(infoStream) ?? throw new InvalidDataException("The backup is incomplete.");
                var files = Path.GetFullPath(Path.Combine(staging, FilesFolder)) + Path.DirectorySeparatorChar;
                foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith(FilesEntry, StringComparison.Ordinal) && e.Name.Length > 0))
                {
                    var target = Path.GetFullPath(Path.Combine(files, entry.FullName[FilesEntry.Length..]));
                    if (!target.StartsWith(files, StringComparison.Ordinal))
                        throw new InvalidDataException("This backup file is damaged.");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target);
                }
            }

            // Prove the key opens the database before anything is replaced.
            using (var store = new LocalStore(Path.Combine(staging, DatabaseEntry), new Vault(key)))
                store.Check();
            File.WriteAllBytes(Path.Combine(staging, KeyEntry), (protectKey ?? (k => k))(key));

            var pending = Path.Combine(dataRoot, PendingFolder);
            if (Directory.Exists(pending))
                Directory.Delete(pending, recursive: true);
            Directory.Move(staging, pending);
            return info.Made;
        }
        catch
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
            throw;
        }
    }

    private const string AsideName = "before-restore ";

    /// <summary>The data earlier restores put aside, newest first, with what each takes up.</summary>
    public static IReadOnlyList<KeptAside> KeptAside(string dataRoot)
    {
        if (!Directory.Exists(dataRoot))
            return [];
        var kept = new List<KeptAside>();
        foreach (var folder in new DirectoryInfo(dataRoot).EnumerateDirectories(AsideName + "*"))
        {
            if (!DateTime.TryParseExact(folder.Name[AsideName.Length..], "yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var at))
                continue;
            var bytes = folder.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Sum(f => f.Length);
            kept.Add(new KeptAside(folder.FullName, new DateTimeOffset(at), bytes));
        }
        return [.. kept.OrderByDescending(k => k.At)];
    }

    /// <summary>True when a restored backup is waiting to be swapped in.</summary>
    public static bool HasPending(string dataRoot) =>
        File.Exists(Path.Combine(dataRoot, PendingFolder, DatabaseEntry));

    /// <summary>Lets go of a restored backup that was waiting for the next start: the data stays as it is.</summary>
    public static void DropPending(string dataRoot)
    {
        var pending = Path.Combine(dataRoot, PendingFolder);
        if (Directory.Exists(pending))
            Directory.Delete(pending, recursive: true);
    }

    /// <summary>
    /// Runs before the database is opened. Moves the current database aside into a "before-restore" folder,
    /// puts the restored one in its place and saves its key. Returns false when nothing was waiting.
    /// </summary>
    /// <remarks>
    /// Throws <see cref="BackupInUseException"/>, changing nothing, when another program still has the database
    /// open: the Claude connector stays running while Claude Desktop is open. Swapping under it would fail, or
    /// let it write into the restored database with the old key. The restore stays waiting for the next start.
    /// </remarks>
    public static bool ApplyPending(string dataRoot, Action<byte[]> saveKey, DateTimeOffset now,
        Func<byte[], byte[]>? unprotectKey = null, Func<string, bool>? inUse = null)
    {
        var pending = Path.Combine(dataRoot, PendingFolder);
        if (!HasPending(dataRoot))
            return false;
        var database = Path.Combine(dataRoot, "webignite.db");
        if ((inUse ?? IsInUse)(database))
            throw new BackupInUseException();
        var restoredKey = (unprotectKey ?? (k => k))(File.ReadAllBytes(Path.Combine(pending, KeyEntry)));

        var aside = Path.Combine(dataRoot, AsideName + now.ToLocalTime().ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(aside);
        foreach (var name in new[] { "webignite.db", "webignite.db-wal", "webignite.db-shm", "vault.key" })
        {
            var current = Path.Combine(dataRoot, name);
            if (File.Exists(current))
                File.Copy(current, Path.Combine(aside, name), overwrite: true);
        }
        PutFiles(Path.Combine(pending, FilesFolder), dataRoot, aside);
        foreach (var name in new[] { "webignite.db-wal", "webignite.db-shm" })
            File.Delete(Path.Combine(dataRoot, name));

        File.Copy(Path.Combine(pending, DatabaseEntry), database, overwrite: true);
        saveKey(restoredKey);
        Directory.Delete(pending, recursive: true);
        return true;
    }

    // The backup's receipts, statements and files on tasks go back where they were; one there now under the same name goes
    // aside first. Files made since the backup stay: nothing points at them, and they may be the only copy. Each is moved
    // on its own, so a start that is cut off part way carries on with the rest.
    private static void PutFiles(string files, string dataRoot, string aside)
    {
        if (!Directory.Exists(files))
            return; // made before backups held files: the ones here are left as they are
        foreach (var path in Directory.GetFiles(files, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(files, path);
            var target = Path.Combine(dataRoot, name);
            if (File.Exists(target))
            {
                var kept = Path.Combine(aside, name);
                Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
                File.Move(target, kept, overwrite: true);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(path, target);
        }
    }

    /// <summary>
    /// Whether another program has the database open. Windows refuses a second open that shares nothing. Elsewhere
    /// that is only ever asked for, not enforced, so SQLite is asked to have the database to itself instead.
    /// </summary>
    internal static bool IsInUse(string path)
    {
        if (!File.Exists(path))
            return false;
        if (!OperatingSystem.IsWindows())
            return !CanHaveToItself(path);
        try
        {
            using var probe = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    private const int SqliteBusy = 5;

    private static bool CanHaveToItself(string path)
    {
        using var database = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false, DefaultTimeout = 1,
        }.ToString());
        try
        {
            database.Open();
            using var command = database.CreateCommand();
            // Two commands: run as one, SQLite passes over the refusal.
            command.CommandText = "PRAGMA locking_mode = EXCLUSIVE";
            command.ExecuteNonQuery();
            command.CommandText = "BEGIN EXCLUSIVE";
            command.ExecuteNonQuery();
            return true;
        }
        catch (SqliteException e)
        {
            // A database too damaged to open isn't in use, and may be the very reason for the restore.
            return e.SqliteErrorCode != SqliteBusy;
        }
    }
}

/// <summary>A restore can't be swapped in while another program (usually Claude Desktop's connector) has the data open.</summary>
public sealed class BackupInUseException() : IOException(
    "The restored backup is waiting, but Claude Desktop still has Ignis's data open. " +
    "Quit Claude Desktop fully, from the tray or the menu bar, then start Ignis again to finish the restore. Nothing was changed.");
