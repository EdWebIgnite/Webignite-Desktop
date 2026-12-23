using System.Security.Cryptography;
using Webignite.Core.Backups;
using Webignite.Data;

namespace Webignite.Tests;

public sealed class BackupTests : IDisposable
{
    private const string Password = "correct horse battery";
    private const int FastIterations = 1_000;
    private readonly string root = Directory.CreateTempSubdirectory("webignite-backup-").FullName;
    private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 10, 30, 0, TimeSpan.FromHours(2));

    private string Data => Path.Combine(root, "data");
    private string Folder => Path.Combine(root, "backups");
    private LocalStore Open(byte[]? withKey = null) => new(Path.Combine(Data, "webignite.db"), new Vault(withKey ?? key));

    private static StoredDocument Stored(Document doc) => Samples.Stored(doc);

    private string MakeBackup(LocalStore store, DateTimeOffset? at = null) =>
        Backups.Seal(Backups.Snapshot(store), key, Password, Folder, at ?? Now, "test", FastIterations);

    public void Dispose() => Directory.Delete(root, recursive: true);

    // The file format

    private static byte[] Read(byte[] file, string password = Password)
    {
        using var open = BackupCrypto.OpenRead(new MemoryStream(file), password);
        var back = new MemoryStream();
        open.CopyTo(back);
        return back.ToArray();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(BackupCrypto.PieceSize)]
    [InlineData(BackupCrypto.PieceSize * 2 + 7)]
    public void Encrypts_and_decrypts_any_size(int size)
    {
        var plain = RandomNumberGenerator.GetBytes(size);
        var sealedData = new MemoryStream();
        BackupCrypto.Encrypt(new MemoryStream(plain), sealedData, Password, FastIterations);

        Assert.Equal(plain, Read(sealedData.ToArray()));
    }

    [Fact]
    public void Wrong_password_is_refused()
    {
        var sealedData = new MemoryStream();
        BackupCrypto.Encrypt(new MemoryStream("hello"u8.ToArray()), sealedData, Password, FastIterations);
        var error = Assert.Throws<BackupPasswordException>(() =>
            Read(sealedData.ToArray(), "not the password"));
        Assert.Contains("password is wrong", error.Message);
    }

    [Fact]
    public void A_changed_byte_is_caught()
    {
        var sealedData = new MemoryStream();
        BackupCrypto.Encrypt(new MemoryStream(RandomNumberGenerator.GetBytes(5000)), sealedData, Password, FastIterations);
        var bytes = sealedData.ToArray();
        bytes[^100] ^= 1;
        Assert.Throws<BackupPasswordException>(() => Read(bytes));
    }

    [Fact]
    public void A_file_cut_after_a_whole_piece_is_caught()
    {
        var sealedData = new MemoryStream();
        BackupCrypto.Encrypt(new MemoryStream(RandomNumberGenerator.GetBytes(BackupCrypto.PieceSize * 2 + 5)), sealedData, Password, FastIterations);
        var bytes = sealedData.ToArray();
        // Header (29) plus the first piece: its length (4), data and tag (16).
        var cut = bytes.AsSpan(0, 29 + 4 + BackupCrypto.PieceSize + 16).ToArray();
        Assert.Throws<BackupPasswordException>(() => Read(cut));
    }

    [Fact]
    public void Other_files_are_refused()
    {
        Assert.Throws<InvalidDataException>(() =>
            Read("not a backup at all, just text"u8.ToArray()));
    }

    [Fact]
    public void A_piece_changed_in_the_middle_is_caught_as_it_is_read()
    {
        var sealedData = new MemoryStream();
        BackupCrypto.Encrypt(new MemoryStream(RandomNumberGenerator.GetBytes(BackupCrypto.PieceSize * 2 + 5)), sealedData, Password, FastIterations);
        var bytes = sealedData.ToArray();
        bytes[29 + 4 + BackupCrypto.PieceSize + 16 + 400] ^= 1;
        Assert.Throws<BackupPasswordException>(() => Read(bytes));
    }

    [Fact]
    public void Any_part_of_it_can_be_read_on_its_own()
    {
        var plain = RandomNumberGenerator.GetBytes(BackupCrypto.PieceSize * 2 + 100);
        var sealedData = new MemoryStream();
        BackupCrypto.Encrypt(new MemoryStream(plain), sealedData, Password, FastIterations);
        using var open = BackupCrypto.OpenRead(new MemoryStream(sealedData.ToArray()), Password);
        Assert.Equal(plain.Length, open.Length);
        foreach (var at in new[] { plain.Length - 50, 0, BackupCrypto.PieceSize - 20, BackupCrypto.PieceSize * 2 })
        {
            open.Position = at;
            var part = new byte[40];
            open.ReadExactly(part);
            Assert.Equal(plain.AsSpan(at, 40).ToArray(), part);
        }
    }

    // Making and restoring

    [Fact]
    public void Receipts_statements_and_files_on_tasks_are_in_the_backup_and_come_back()
    {
        string At(string folder, string name) => Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar));
        void Put(string folder, string name, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(folder, name))!);
            File.WriteAllText(At(folder, name), text);
        }
        string[] kept = ["receipts/e1/Slip è.pdf", "statements/Card/2026-10.csv", "attachments/t1/a1/Brief.docx"];
        foreach (var name in kept)
            Put(Data, name, "first " + name);
        Put(Data, "logs/today.log", "not this");
        using (var store = Open())
            Backups.Seal(Backups.Snapshot(store), key, Password, Folder, Now, "test", FastIterations, Data);
        var file = Backups.List(Folder)[0].Path;

        // On an empty PC they are all there again, and the logs aren't.
        var newPc = Path.Combine(root, "new-pc");
        Backups.Stage(file, Password, newPc);
        Backups.ApplyPending(newPc, _ => { }, Now);
        Assert.All(kept, name => Assert.Equal("first " + name, File.ReadAllText(At(newPc, name))));
        Assert.False(Directory.Exists(Path.Combine(newPc, "logs")));

        // Over data that has moved on: the backup's copy is back, what was there is kept aside, and a newer file stays.
        Put(Data, kept[0], "changed since");
        Put(Data, "receipts/e2/New.pdf", "newer");
        Backups.Stage(file, Password, Data);
        Backups.ApplyPending(Data, _ => { }, Now);
        Assert.Equal("first " + kept[0], File.ReadAllText(At(Data, kept[0])));
        Assert.Equal("changed since", File.ReadAllText(At(Assert.Single(Directory.GetDirectories(Data, "before-restore *")), kept[0])));
        Assert.Equal("newer", File.ReadAllText(At(Data, "receipts/e2/New.pdf")));
    }

    [Fact]
    public void A_backup_from_before_files_were_in_it_leaves_the_files_here_alone()
    {
        Directory.CreateDirectory(Path.Combine(Data, "receipts", "e1"));
        File.WriteAllText(Path.Combine(Data, "receipts", "e1", "Slip.pdf"), "still here");
        using (var store = Open())
            MakeBackup(store);
        Backups.Stage(Backups.List(Folder)[0].Path, Password, Data);
        Backups.ApplyPending(Data, _ => { }, Now);
        Assert.Equal("still here", File.ReadAllText(Path.Combine(Data, "receipts", "e1", "Slip.pdf")));
    }

    [Fact]
    public void A_backup_restores_everything_on_another_pc()
    {
        string id;
        using (var store = Open())
        {
            id = store.Save(Stored(Samples.Completed(Samples.NewInvoice()))).Id;
            store.SetSetting("documents", new DocumentSettings { InvoiceDueDays = 21 });
            MakeBackup(store);
        }
        var file = Assert.Single(Backups.List(Folder)).Path;
        Assert.Equal("WBAK"u8.ToArray(), File.ReadAllBytes(file)[..4]);

        // A new PC: empty data folder and a different key.
        var newPc = Path.Combine(root, "new-pc");
        var made = Backups.Stage(file, Password, newPc);
        Assert.Equal(Now, made);
        Assert.True(Backups.HasPending(newPc));

        byte[]? savedKey = null;
        Assert.True(Backups.ApplyPending(newPc, k => savedKey = k, Now));
        Assert.Equal(key, savedKey);
        Assert.False(Backups.HasPending(newPc));

        using var restored = new LocalStore(Path.Combine(newPc, "webignite.db"), new Vault(savedKey!));
        Assert.Equal("Karoo Coffee Roasters", restored.Get(id)!.Document.Customer.Name);
        Assert.Equal(21, restored.GetSetting<DocumentSettings>("documents")!.InvoiceDueDays);
    }

    [Fact]
    public void Restoring_keeps_the_current_data_aside()
    {
        using (var store = Open())
        {
            store.Save(Stored(Samples.Completed(Samples.NewInvoice())));
            MakeBackup(store);
        }
        File.WriteAllBytes(Path.Combine(Data, "vault.key"), [1, 2, 3]);

        Backups.Stage(Backups.List(Folder)[0].Path, Password, Data);
        Backups.ApplyPending(Data, _ => { }, Now);

        var aside = Assert.Single(Directory.GetDirectories(Data, "before-restore *"));
        Assert.True(File.Exists(Path.Combine(aside, "webignite.db")));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(aside, "vault.key")));
    }

    [Fact]
    public void A_wrong_password_leaves_nothing_staged()
    {
        using (var store = Open())
            MakeBackup(store);
        Assert.Throws<BackupPasswordException>(() => Backups.Stage(Backups.List(Folder)[0].Path, "wrong password", Data));
        Assert.False(Backups.HasPending(Data));
        Assert.False(Directory.Exists(Path.Combine(Data, Backups.PendingFolder + ".tmp")));
    }

    [Fact]
    public void Nothing_pending_means_nothing_changes() =>
        Assert.False(Backups.ApplyPending(Data, _ => throw new InvalidOperationException(), Now));

    [Fact]
    public void Only_the_newest_fourteen_are_kept()
    {
        using var store = Open();
        for (var day = 0; day < 16; day++)
            MakeBackup(store, Now.AddDays(day));
        File.WriteAllText(Path.Combine(Folder, "my notes.txt"), "keep me");

        var kept = Backups.List(Folder);
        Assert.Equal(BackupRules.Keep, kept.Count);
        Assert.Equal(Now.AddDays(15), kept[0].Made);
        Assert.Equal(Now.AddDays(2), kept[^1].Made);
        Assert.True(File.Exists(Path.Combine(Folder, "my notes.txt")));
    }

    [Fact]
    public void Backing_up_many_times_in_a_day_leaves_the_days_before_it()
    {
        static BackupFile At(int day, int hour) => new($"{day}-{hour}", new DateTimeOffset(2026, 11, day, hour, 0, 0, TimeSpan.FromHours(2)).ToLocalTime());
        // One a day for ten days, then twenty by hand on the eleventh.
        List<BackupFile> files = [.. Enumerable.Range(1, 10).Select(day => At(day, 12)), .. Enumerable.Range(0, 20).Select(n => new BackupFile("hand" + n, At(11, 12).Made.AddMinutes(n)))];
        var gone = BackupRules.ToRemove(files);
        Assert.Equal(6, gone.Count);
        Assert.All(gone, f => Assert.StartsWith("hand", f.Path, StringComparison.Ordinal));
        Assert.DoesNotContain(gone, f => f.Path == "hand19");
    }

    [Fact]
    public void A_new_password_says_the_older_backups_still_need_the_old_one()
    {
        Assert.Equal("", BackupRules.OlderNeedOldPassword(0));
        Assert.Contains("still opens only with the old password", BackupRules.OlderNeedOldPassword(1), StringComparison.Ordinal);
        Assert.Contains("The 9 backups made before now", BackupRules.OlderNeedOldPassword(9), StringComparison.Ordinal);
    }

    [Fact]
    public void A_copy_that_cant_be_made_says_why_and_leaves_nothing()
    {
        var temporary = Directory.CreateDirectory(Path.Combine(root, "temporary")).FullName;
        var store = Open();
        store.Dispose();
        Assert.ThrowsAny<Exception>(() => Backups.Snapshot(store, temporary));
        Assert.Empty(Directory.EnumerateFileSystemEntries(temporary));
        Assert.Contains("free space", Backups.CopyProblem(13), StringComparison.Ordinal);
        Assert.DoesNotContain("free space", Backups.CopyProblem(10), StringComparison.Ordinal);
    }

    [Fact]
    public void The_key_check_catches_the_wrong_key()
    {
        using (var store = Open())
            store.SetSetting("documents", new DocumentSettings());
        using var wrong = Open(RandomNumberGenerator.GetBytes(32));
        Assert.ThrowsAny<CryptographicException>(wrong.Check);
    }

    // Rules

    [Fact]
    public void Due_once_a_day()
    {
        Assert.True(BackupRules.IsDue(new BackupSettings(), Now));
        Assert.False(BackupRules.IsDue(new BackupSettings { LastBackup = Now.AddHours(-23) }, Now));
        Assert.True(BackupRules.IsDue(new BackupSettings { LastBackup = Now.AddHours(-24) }, Now));
    }

    [Fact]
    public void File_names_read_back()
    {
        var name = BackupRules.FileName(Now);
        Assert.EndsWith(".wbak", name);
        Assert.Equal(Now, BackupRules.MadeAt(name));
        Assert.Null(BackupRules.MadeAt("holiday.wbak"));
    }

    [Theory]
    [InlineData("short", "short", "at least 10")]
    [InlineData("long enough one", "long enough two", "don't match")]
    [InlineData("long enough one", "long enough one", null)]
    public void Password_rules(string password, string repeated, string? problem)
    {
        var result = BackupRules.PasswordProblem(password, repeated);
        if (problem is null)
            Assert.Null(result);
        else
            Assert.Contains(problem, result);
    }

    [Fact]
    public void Status_text()
    {
        Assert.StartsWith("Backups are off", BackupRules.Status(new BackupSettings(), false, Now));
        Assert.StartsWith("Last backup today at", BackupRules.Status(new BackupSettings { LastBackup = Now.AddHours(-1) }, true, Now));
        Assert.StartsWith("The last backup failed",
            BackupRules.Status(new BackupSettings { LastBackup = Now.AddDays(-1), LastProblem = "Folder missing.", LastProblemAt = Now }, true, Now));
        Assert.True(BackupRules.Overdue(new BackupSettings { LastBackup = Now.AddDays(-3) }, true, Now));
        Assert.False(BackupRules.Overdue(new BackupSettings { LastBackup = Now.AddDays(-1) }, true, Now));
    }
}
