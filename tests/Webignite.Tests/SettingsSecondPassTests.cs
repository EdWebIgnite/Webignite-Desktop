using System.Security.Cryptography;
using System.Text.Json;
using Webignite.Core.Accounts;
using Webignite.Core.Backups;
using Webignite.Core.Calendar;
using Webignite.Core.Mail;
using Webignite.Core.People;
using Webignite.Core.Sync;
using Webignite.Data;
using Webignite.Server;

namespace Webignite.Tests;

/// <summary>Settings, the second pass of docs/bug-review.md: the rules, the backups, and the sync server's side of it.</summary>
public sealed class SettingsSecondPassTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-settings-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    // Settings changed on both PCs

    private static JsonElement Json(string text) => JsonSerializer.Deserialize<JsonElement>(text);

    [Fact] // S19
    public void What_each_pc_changed_in_a_setting_is_kept()
    {
        var merged = SharedSettings.Merge("documents",
            Json("""{"quote_days":30,"invoice_days":7,"terms":"None"}"""),
            Json("""{"quote_days":14,"invoice_days":7,"terms":"Mine"}"""),
            Json("""{"quote_days":30,"invoice_days":21,"terms":"Theirs"}"""));
        Assert.Equal(14, merged.GetProperty("quote_days").GetInt32());
        Assert.Equal(21, merged.GetProperty("invoice_days").GetInt32());
        Assert.Equal("Theirs", merged.GetProperty("terms").GetString()); // both changed it: the later one
    }

    [Fact] // S19
    public void Companies_added_changed_and_removed_on_two_pcs_come_together()
    {
        var merged = SharedSettings.Merge("companies",
            Json("""{"companies":[{"id":"a","name":"Karoo","colour":"blue"},{"id":"b","name":"Berg","colour":"red"}]}"""),
            Json("""{"companies":[{"id":"a","name":"Karoo","colour":"teal"},{"id":"b","name":"Berg","colour":"red"},{"id":"c","name":"Kus","colour":"green"}]}"""),
            Json("""{"companies":[{"id":"a","name":"Karoo Coffee","colour":"blue"}]}"""));
        var all = merged.GetProperty("companies").EnumerateArray().Select(c => $"{c.GetProperty("id")} {c.GetProperty("name")} {c.GetProperty("colour")}");
        Assert.Equal(["a Karoo Coffee teal", "c Kus green"], all);
    }

    [Fact] // S30
    public void A_card_remembered_from_a_bill_on_one_pc_doesnt_undo_the_other()
    {
        var merged = SharedSettings.Merge("xero",
            Json("""{"client_id":"abc","tenant_id":"t1","account_code":"200"}"""),
            Json("""{"client_id":"abc","tenant_id":"t1","account_code":"201"}"""),
            Json("""{"client_id":"abc","tenant_id":"t1","account_code":"200","payment_account_id":"bank"}"""));
        Assert.Equal(("201", "bank"), (merged.GetProperty("account_code").GetString(), merged.GetProperty("payment_account_id").GetString()));
    }

    [Fact] // S19, S21
    public void Another_organisation_brings_its_own_accounts()
    {
        var picked = """{"client_id":"abc","tenant_id":"t2"}""";
        var merged = SharedSettings.Merge("xero", Json("""{"client_id":"abc","tenant_id":"t1","account_code":"200"}"""),
            Json(picked), Json("""{"client_id":"abc","tenant_id":"t1","account_code":"201"}"""));
        Assert.True(JsonElement.DeepEquals(Json(picked), merged));
    }

    // Claude Desktop's settings file

    [Theory] // S22
    [InlineData("[]")]
    [InlineData("""{"mcpServers":[]}""")]
    [InlineData("""{"mcpServers":{"webignite":"text"}}""")]
    [InlineData("""{"mcpServers":{"webignite":{"command":5}}}""")]
    [InlineData("""{"mcpServers":{"webignite":{"command":"a"},"webignite":{"command":"b"}}}""")]
    [InlineData("not json")]
    [InlineData("")]
    public void A_settings_file_in_another_shape_has_no_connector(string file) =>
        Assert.False(ClaudeDesktopConfig.HasConnector(file, "a"));

    [Fact] // S22
    public void A_name_there_twice_is_a_mistake_to_be_told_not_a_crash()
    {
        var wrong = Assert.Throws<FormatException>(() => ClaudeDesktopConfig.WithConnector("""{"mcpServers":{"x":{},"x":{}}}""", "a"));
        Assert.Contains("left alone", wrong.Message, StringComparison.Ordinal);
        Assert.True(ClaudeDesktopConfig.HasConnector(ClaudeDesktopConfig.WithConnector("""{"mcpServers":{"x":{}}}""", "a"), "a"));
    }

    // A company's own mailbox

    [Fact] // S29
    public void A_companys_mailbox_is_found_by_its_address_on_the_other_pc()
    {
        static MailAccount Box(string id, string address) => new() { Id = id, DisplayName = "Karoo", Address = address, ImapHost = "mail", SmtpHost = "mail" };
        var company = new Company("karoo", "Karoo", "blue") { MailboxId = "on-the-first-pc", MailboxAddress = "accounts@karoo.co.za" };
        Assert.Equal("m2", company.MailboxAmong([Box("m1", "eddie@webignite.co.za"), Box("m2", "Accounts@karoo.co.za")])!.Id);
        Assert.Null(company.MailboxAmong([Box("m1", "eddie@webignite.co.za")]));
        Assert.Null(new Company("berg", "Berg", "red").MailboxAmong([Box("m1", "eddie@webignite.co.za")]));
    }

    // Backups

    [Fact] // S33
    public void A_backup_dated_in_the_future_doesnt_stop_backups()
    {
        Assert.True(BackupRules.IsDue(new BackupSettings { LastBackup = Now.AddYears(1) }, Now));
        Assert.False(BackupRules.IsDue(new BackupSettings { LastBackup = Now.AddMinutes(3) }, Now)); // the clock was only put right
        var failed = BackupRules.Believable(new BackupSettings { LastBackup = Now.AddYears(1) }, Now) with { LastProblem = "The drive is full.", LastProblemAt = Now };
        Assert.True(BackupRules.LastFailed(failed));
    }

    [Fact] // S34
    public void A_backups_name_says_which_pc_it_is_from()
    {
        var name = BackupRules.FileName(Now, "EDDIE-PC (2)");
        Assert.EndsWith(" (EDDIE-PC2).wbak", name, StringComparison.Ordinal);
        Assert.Equal((Now, "EDDIE-PC2"), (BackupRules.Of(name)!.Made, BackupRules.Of(name)!.Pc));
        Assert.Equal((Now, null), (BackupRules.Of(BackupRules.FileName(Now))!.Made, BackupRules.Of(BackupRules.FileName(Now))!.Pc));
        Assert.Null(BackupRules.MadeAt("Webignite backup 2026-11-01 103000 copy.wbak"));
        Assert.Null(BackupRules.MadeAt("Webignite backup 2026-11-01 103000 ().wbak"));
    }

    private const string Password = "correct horse battery";

    private string Shared => Path.Combine(folder, "backups");

    private void BackUp(LocalStore store, byte[] key, DateTimeOffset at, string pc, Action<string, Exception>? couldNotRemove = null) =>
        Backups.Seal(Backups.Snapshot(store), key, Password, Shared, at, "test", 1000, pc: pc, couldNotRemove: couldNotRemove);

    [Fact] // S34
    public void Two_pcs_in_one_folder_each_keep_fourteen()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        using var store = new LocalStore(Path.Combine(folder, "app.db"), new Vault(key));
        for (var day = 0; day < BackupRules.Keep + 2; day++)
        {
            BackUp(store, key, Now.AddDays(day), "EDDIE");
            BackUp(store, key, Now.AddDays(day).AddHours(1), "LIZE");
        }
        var all = Backups.List(Shared);
        Assert.Equal([BackupRules.Keep, BackupRules.Keep], all.GroupBy(f => f.Pc).Select(g => g.Count()));
        Assert.Equal(BackupRules.Keep, BackupRules.OfThisPc(all, "eddie").Count);
    }

    [Fact] // S32
    public void An_old_backup_that_cant_be_deleted_doesnt_lose_the_new_one()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        using var store = new LocalStore(Path.Combine(folder, "app.db"), new Vault(key));
        // One that can't be deleted on any system, whoever runs the test: a folder with something in it.
        var stuck = Path.Combine(Shared, BackupRules.FileName(Now.AddDays(-1), "EDDIE"));
        for (var day = 0; day < BackupRules.Keep; day++)
            BackUp(store, key, Now.AddDays(day), "EDDIE");
        File.WriteAllText(stuck, "old");
        var left = new List<string>();
        using (Hold(stuck))
            BackUp(store, key, Now.AddDays(BackupRules.Keep), "EDDIE", (path, _) => left.Add(Path.GetFileName(path)));
        Assert.Contains(Backups.List(Shared), f => f.Made == Now.AddDays(BackupRules.Keep));
        if (OperatingSystem.IsWindows())
            Assert.Contains(Path.GetFileName(stuck), left);
    }

    // Open without sharing, which is what stops Windows deleting it.
    private static FileStream Hold(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.None);

    [Fact] // S35
    public void What_a_restore_put_aside_is_listed_with_its_size()
    {
        Assert.Empty(Backups.KeptAside(Path.Combine(folder, "nothing")));
        var data = Path.Combine(folder, "data");
        Directory.CreateDirectory(Path.Combine(data, "before-restore 2026-12-01 101500", "attachments"));
        Directory.CreateDirectory(Path.Combine(data, "before-restore of mine"));
        File.WriteAllBytes(Path.Combine(data, "before-restore 2026-12-01 101500", "webignite.db"), new byte[2000]);
        File.WriteAllBytes(Path.Combine(data, "before-restore 2026-12-01 101500", "attachments", "a.pdf"), new byte[1000]);

        var kept = Assert.Single(Backups.KeptAside(data));
        Assert.Equal((3000L, new DateTime(2026, 12, 1, 10, 15, 0)), (kept.Bytes, kept.At.LocalDateTime));
        Assert.Contains("takes up 3 KB", BackupRules.AsideText([kept], Now), StringComparison.Ordinal);
        Assert.Contains("before 2 restores", BackupRules.AsideText([kept, kept], Now), StringComparison.Ordinal);
        Assert.Equal("", BackupRules.AsideText([], Now));
    }

    // The setup guide and the invitation

    [Fact] // S46
    public void The_same_step_stays_on_screen_when_xero_is_switched_part_way()
    {
        var (with, without) = (SetupGuide.Steps(true), SetupGuide.Steps(false));
        int At(IReadOnlyList<SetupStep> steps, string key) => steps.ToList().FindIndex(s => s.Key == key);
        Assert.Equal("clients", without[SetupGuide.Moved(with, At(with, "clients"), without)].Key);
        Assert.Equal("clients", with[SetupGuide.Moved(without, At(without, "clients"), with)].Key);
        Assert.Equal("chatgpt", without[SetupGuide.Moved(with, At(with, "xero"), without)].Key); // the step itself went
        Assert.Equal(without.Count - 1, SetupGuide.Moved(with, with.Count - 1, without));
    }

    [Fact] // S46
    public void The_invitation_leaves_xero_out_when_it_isnt_used_and_says_where_the_mac_one_is()
    {
        var with = InvitePackage.Message("ABCD", Now, "Eddie", System.Globalization.CultureInfo.InvariantCulture);
        var without = InvitePackage.Message("ABCD", Now, "Eddie", System.Globalization.CultureInfo.InvariantCulture, xero: false);
        Assert.Contains("Xero", with, StringComparison.Ordinal);
        Assert.DoesNotContain("Xero", without, StringComparison.Ordinal);
        Assert.Contains("ChatGPT", without, StringComparison.Ordinal);
        Assert.All([with, without], m => Assert.Contains(InvitePackage.MacLink, m, StringComparison.Ordinal));
    }

    [Theory] // S39
    [InlineData("eddie@webignite.co.za", "eddie@webignite.co.za")]
    [InlineData("c_188abc@group.calendar.google.com", "A Google calendar")]
    [InlineData("en.sa#holiday@group.v.calendar.google.com", "A Google calendar")]
    [InlineData("primary", "A Google calendar")]
    public void A_google_calendar_with_no_name_yet_isnt_shown_by_its_code(string id, string shown) =>
        Assert.Equal(shown, DiaryCalendar.GoogleNameOf(id));

    [Fact] // S31
    public void A_newer_tunnel_program_is_looked_for_once_a_day()
    {
        Assert.True(ChatGptTunnel.LookDue(null, Now));
        Assert.False(ChatGptTunnel.LookDue(Now.AddHours(-23), Now));
        Assert.True(ChatGptTunnel.LookDue(Now.AddDays(-1), Now));
        Assert.True(ChatGptTunnel.LookDue(Now.AddDays(3), Now));
    }

    // The sync server

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Time { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Time;
    }

    private static string Key(string seed) => Convert.ToBase64String(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(seed)));
    private static readonly string Locked = WorkspaceKeys.Wrap(WorkspaceKeys.NewKey(), WorkspaceKeys.NewKey(), WorkspaceKeys.ForMember);
    private static readonly string Salt = Convert.ToBase64String(new byte[AccountKeys.SaltBytes]);

    [Fact] // S43
    public void Guessing_the_two_factor_code_is_stopped_when_resetting_and_when_switching_it_off()
    {
        var clock = new Clock(Now);
        var store = new ServerStore(Path.Combine(folder, "direct.db"));
        var accounts = new AccountService(store, new ServerKeys(RandomNumberGenerator.GetBytes(32)), clock);
        var signedUp = accounts.SignUp(new SignUpRequest("eddie@webignite.co.za", Salt, AccountKeys.Rounds, Key("eddie"), "Webignite", null, "PC", Locked, Locked, Key("r"))).Value!;
        var session = accounts.Authenticate(signedUp.AccessToken)!;
        var secret = Base32.Decode(accounts.StartTwoFactor(session.AccountId).Value!.Secret)!;
        var codes = accounts.ConfirmTwoFactor(session.AccountId, Totp.Code(secret, Totp.StepOf(clock.Time))).Value!.Codes;
        ResetRequest Reset(string code) => new("eddie@webignite.co.za", Key("r"), Salt, AccountKeys.Rounds, Key("new"), Locked, "PC", Locked, Key("r2"), code);

        for (var i = 0; i < AccountService.TriesBeforeLock; i++)
            Assert.Equal(400, accounts.StopTwoFactor(session, "000000", "203.0.113.9").Status);
        Assert.Equal(429, accounts.StopTwoFactor(session, codes[0], "203.0.113.9").Status);
        Assert.Equal(429, accounts.Reset(Reset(codes[0]), "203.0.113.9").Status);

        for (var i = 0; i < AccountService.TriesBeforeLock; i++)
            Assert.Equal(401, accounts.Reset(Reset("000000"), "198.51.100.4").Status);
        Assert.Equal(429, accounts.Reset(Reset(codes[0]), "198.51.100.4").Status);

        // A quarter of an hour later the right code works again.
        clock.Time = clock.Time.AddMinutes(16);
        Assert.Null(accounts.Reset(Reset(codes[0]), "198.51.100.4").Problem);
    }
}
