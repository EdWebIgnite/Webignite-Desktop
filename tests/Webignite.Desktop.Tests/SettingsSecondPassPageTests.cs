using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Webignite.Core.Accounts;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.People;
using Webignite.Core.Projects;
using Webignite.Core.Tools;
using Webignite.Core.Writing;
using Webignite.Data;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Settings, the second pass of docs/bug-review.md, as the person meets it on the page.</summary>
public sealed class SettingsSecondPassPageTests
{
    private static Func<Action> Undo(TestApp app)
    {
        Action? undo = null;
        app.Services.ShowNote = (_, _, act) => undo = act;
        return () => undo ?? throw new InvalidOperationException("Nothing offered an Undo.");
    }

    private static void Companies(TestApp app, params string[] names) =>
        app.Services.Settings.Companies = new CompanySettings { Companies = [.. names.Select(n => new Company(n.ToLowerInvariant(), n, "blue"))] };

    [Fact] // S21
    public void Another_xero_organisation_starts_without_the_last_ones_accounts()
    {
        var before = new XeroSettings { ClientId = "abc", TenantId = "t1", TenantName = "Webignite", AccountCode = "200", BrandingThemeId = "x", PaymentAccountId = "bank" };
        Assert.Equal(before with { TenantName = "Webignite (Pty) Ltd" }, before.ConnectedTo("t1", "Webignite (Pty) Ltd"));
        Assert.Equal(new XeroSettings { ClientId = "abc", TenantId = "t2", TenantName = "Karoo" }, before.ConnectedTo("t2", "Karoo"));
        // Accounts that came from the other PC before this one signed in stay.
        Assert.Equal("200", (before with { TenantId = null }).ConnectedTo("t1", "Webignite").AccountCode);
    }

    [Fact] // S24
    public Task Branding_typed_for_one_company_is_kept_while_another_is_looked_at() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Companies(app, "Karoo", "Berg");
        using var settings = new SettingsViewModel(app.Services);
        var brand = settings.MailBrand;
        brand.BrandFor = brand.BrandFors.Single(c => c.Value == "karoo");
        brand.BrandPhone = "021 555 0100";
        brand.BrandFor = brand.BrandFors.Single(c => c.Value == "berg");
        Assert.Equal("", brand.BrandPhone);
        Assert.Contains("your mail layout", settings.Unsaved(), StringComparison.Ordinal);
        brand.BrandFor = brand.BrandFors.Single(c => c.Value == "karoo");
        Assert.Equal("021 555 0100", brand.BrandPhone);
        brand.SaveBrandCommand.Execute(null);
        Assert.Null(settings.Unsaved());
        Assert.Equal(["karoo"], app.Services.Settings.CompanyBrands.Keys);
    });

    [Fact] // S24
    public Task A_company_goes_back_to_the_shared_branding_and_undo_brings_its_own_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var undo = Undo(app);
        Companies(app, "Karoo");
        using var settings = new SettingsViewModel(app.Services);
        var brand = settings.MailBrand;
        Assert.False(brand.HasOwnBrand);
        brand.BrandFor = brand.BrandFors.Single(c => c.Value == "karoo");
        Assert.False(brand.HasOwnBrand);
        brand.BrandPhone = "021 555 0100";
        brand.SaveBrandCommand.Execute(null);
        Assert.True(brand.HasOwnBrand);
        brand.UseSharedBrandCommand.Execute(null);
        Assert.Empty(app.Services.Settings.CompanyBrands);
        Assert.False(brand.HasOwnBrand);
        undo()();
        Assert.Equal("021 555 0100", app.Services.Settings.CompanyBrands["karoo"].Phone);
    });

    [Fact] // S25, S41
    public Task What_is_typed_for_the_tunnel_the_server_and_the_names_is_kept_and_told_on_closing() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var settings = new SettingsViewModel(app.Services);
        settings.Refresh(); // as opening the page does
        Assert.Null(settings.Unsaved());
        settings.ChatGpt.ChatGptTunnelId = "tunnel_half";
        settings.Account.PartnerName = "Lize";
        settings.Account.SyncServer = "https://sync.example.co.za";
        settings.Refresh();
        settings.Open("organisation");
        Assert.Equal(("tunnel_half", "Lize", "https://sync.example.co.za"), (settings.ChatGpt.ChatGptTunnelId, settings.Account.PartnerName, settings.Account.SyncServer));
        var told = settings.Unsaved();
        Assert.Contains("the ChatGPT tunnel", told, StringComparison.Ordinal);
        Assert.Contains("the sync server's address", told, StringComparison.Ordinal);
        Assert.Contains("your name and your partner's", told, StringComparison.Ordinal);
    });

    [Fact] // S42
    public Task Closing_says_the_recovery_key_and_codes_are_still_to_be_kept() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var settings = new SettingsViewModel(app.Services);
        settings.Account.NewRecoveryKey = "ABCD";
        settings.Account.RecoveryCodesText = "1234";
        Assert.Contains("recovery key", settings.Unsaved(), StringComparison.Ordinal);
        Assert.Contains("two-factor recovery codes", settings.Unsaved(), StringComparison.Ordinal);
        settings.Account.RecoveryKeyKeptCommand.Execute(null);
        settings.Account.RecoveryCodesKeptCommand.Execute(null);
        Assert.Null(settings.Unsaved());
    });

    [Fact] // S26, S27, S28
    public Task A_name_changed_here_keeps_the_colour_picked_elsewhere_and_undo_puts_things_back_in_place() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var undo = Undo(app);
        Companies(app, "Karoo", "Berg", "Kus");
        app.Services.Settings.Team = app.Services.Team() with { People = [new Principal("a", "Anna", "blue"), new Principal("b", "Ben", "red"), new Principal("c", "Cleo", "teal")] };
        var page = new SettingsPeopleViewModel(app.Services);
        page.Refresh();

        // Another page picks a colour while this one is open; the name then typed here leaves it.
        var team = app.Services.Team();
        app.Services.Settings.Team = team with { People = [.. team.People.Select(p => p.Id == "a" ? p with { Colour = "green" } : p)] };
        page.People[0].Name = "Annelie";
        Assert.Equal(("Annelie", "green"), (app.Services.Team().People[0].Name, app.Services.Team().People[0].Colour));

        // An open Billing stays open when something else is added.
        page.Companies[0].ToggleBillingCommand.Execute(null);
        var open = page.Companies[0].Billing;
        page.NewCompany = "Vlei";
        page.AddCompanyCommand.Execute(null);
        Assert.NotNull(open);
        Assert.Same(open, page.Companies[0].Billing);

        page.Companies[1].RemoveCommand.Execute(null);
        Assert.Equal(["Karoo", "Kus", "Vlei"], page.Companies.Select(c => c.Name));
        // One with the same name made meanwhile is another company, so both can be there.
        page.NewCompany = "Berg";
        page.AddCompanyCommand.Execute(null);
        undo()();
        Assert.Equal(["Karoo", "Berg", "Kus", "Vlei", "Berg"], page.Companies.Select(c => c.Name));
        Assert.Equal(5, app.Services.Settings.Companies.Companies.Select(c => c.Id).Distinct().Count());

        page.People[1].RemoveCommand.Execute(null);
        undo()();
        Assert.Equal(["Annelie", "Ben", "Cleo"], app.Services.Team().People.Select(p => p.Name));
    });

    [Fact] // S26
    public Task The_diaries_section_doesnt_put_an_old_name_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var settings = new SettingsViewModel(app.Services);
        _ = settings.DiarySetup;
        settings.Account.MyName = "Eduard";
        settings.Account.SaveTeamCommand.Execute(null);
        settings.Open("diaries");
        Assert.Equal("Eduard", app.Services.Team().Me!.Name);
        Assert.Null(settings.Unsaved());
    });

    [Fact] // S29
    public Task A_mail_says_when_the_companys_own_mailbox_isnt_on_this_pc() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Assert.Null(app.Services.Drafts.WithMailboxNote(null, null));
        app.Services.Settings.Companies = new CompanySettings
        {
            Companies = [new Company("karoo", "Karoo", "blue") { MailboxId = "elsewhere", MailboxAddress = "accounts@karoo.co.za" }, new Company("berg", "Berg", "red")],
        };
        Assert.Equal("Karoo's own mailbox (accounts@karoo.co.za) isn't on this PC, so this goes from the usual one. Sent as is.",
            app.Services.Drafts.WithMailboxNote("karoo", "Sent as is."));
        Assert.Equal("Sent as is.", app.Services.Drafts.WithMailboxNote("berg", "Sent as is."));
    });

    [Fact] // S36
    public Task A_folder_picked_is_said_under_its_own_card() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var settings = new SettingsViewModel(app.Services);
        settings.SetClientRoot(Path.GetTempPath());
        settings.SetScreenshotFolder(Path.GetTempPath());
        Assert.Contains("Client folders", settings.FilesMessage, StringComparison.Ordinal);
        Assert.Contains("Screenshots", settings.ShortcutMessage, StringComparison.Ordinal);
        Assert.Equal("", settings.BackupMessage);
    });

    [Fact] // S37
    public Task The_shortcuts_are_let_go_while_keys_are_picked() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var held = new List<bool>();
        app.Services.HoldShortcuts = held.Add;
        using var settings = new SettingsViewModel(app.Services);
        settings.PickingKeys(true);
        settings.PickingKeys(false);
        Assert.Equal([true, false], held);
    });

    [Fact] // S39
    public Task Unticking_the_last_language_switches_the_spelling_check_off() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var page = new SettingsSpellingViewModel(app.Services);
        page.LoadSpelling();
        Assert.Equal(Spelling.Usual, page.SpellLanguages.Where(l => l.IsOn).Select(l => l.Tag));
        foreach (var language in page.SpellLanguages.ToList())
            language.IsOn = false;
        Assert.False(page.SpellCheckOn);
        Assert.False(app.Services.Settings.SpellCheck.On);
        page.SpellCheckOn = true;
        Assert.Equal(Spelling.Usual, page.SpellLanguages.Where(l => l.IsOn).Select(l => l.Tag));
        Assert.True(app.Services.Settings.SpellCheck.On);

        var rows = page.SpellLanguages.ToList();
        page.LoadSpelling(); // nothing changed, so the ticks aren't made again under the mouse
        Assert.Equal(rows, page.SpellLanguages);
    });

    [Fact] // S39
    public Task A_tag_added_in_files_shows_when_its_section_is_opened() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var settings = new SettingsViewModel(app.Services);
        app.Services.FileTags.AddTag("Signed");
        settings.Open("files");
        Assert.Contains(settings.FileTags.FileTagRows, r => r.Name == "Signed");
        var rows = settings.FileTags.FileTagRows.ToList();
        settings.Refresh();
        Assert.Equal(rows, settings.FileTags.FileTagRows);
    });

    [Fact] // S48
    public Task A_field_taken_off_comes_back_where_it_was() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var undo = Undo(app);
        app.Services.Settings.Documents = app.Services.Settings.Documents with { Fields = [new("Order"), new("Site"), new("Term", false)] };
        using var settings = new SettingsViewModel(app.Services);
        settings.DocumentFieldRows[1].RemoveCommand.Execute(null);
        Assert.Equal(["Order", "Term"], app.Services.Settings.Documents.Fields.Select(f => f.Name));
        undo()();
        Assert.Equal(["Order", "Site", "Term"], app.Services.Settings.Documents.Fields.Select(f => f.Name));
    });

    [Fact] // S48
    public Task Emptying_the_days_to_type_others_keeps_the_ones_saved() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var settings = new SettingsViewModel(app.Services);
        var sweep = settings.MorningSweep;
        sweep.QuietAfterDays = 5;
        sweep.QuietAfterDays = null;
        Assert.Equal(5, sweep.QuietAfterDays);
    });

    [Fact] // S46
    public Task Switching_xero_off_in_the_guide_goes_on_to_the_next_step() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Documents = app.Services.Settings.Documents with { UseXero = true };
        var guide = new MainViewModel(app.Services).WelcomePart;
        guide.StartGuide();
        while (guide.GuideStep.Key != "xero")
            guide.GuideNextCommand.Execute(null);
        app.Services.Settings.Documents = app.Services.Settings.Documents with { UseXero = false };
        guide.GuideNextCommand.Execute(null);
        Assert.Equal("chatgpt", guide.GuideStep.Key);
        guide.GuideNextCommand.Execute(null);
        Assert.Equal("overview", guide.GuideStep.Key);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs(); // the pages read again after the switch, before the data is closed
    });

    // The tunnel program for ChatGPT

    private sealed class Releases : HttpMessageHandler
    {
        private static readonly string[] Kinds = ["windows-amd64", "windows-arm64", "darwin-amd64", "darwin-arm64"];
        public string Tag { get; set; } = "v0.0.1";
        public bool Unreachable { get; set; }
        public bool WrongSum { get; set; }
        public int Downloads { get; private set; }

        private byte[] Zip()
        {
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var name in new[] { "tunnel-client", "tunnel-client.exe" })
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                    writer.Write(Tag);
                }
            }
            return stream.ToArray();
        }

        private byte[] zip = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (Unreachable)
                throw new HttpRequestException("No internet.");
            var names = Kinds.Select(k => $"tunnel-client-{Tag}-{k}.zip").ToList();
            var path = request.RequestUri!.AbsolutePath;
            HttpContent content;
            if (path.EndsWith("/latest", StringComparison.Ordinal))
            {
                zip = Zip();
                content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new
                {
                    tag_name = Tag,
                    assets = names.Append("SHA256SUMS.txt").Select(n => new { name = n, browser_download_url = "https://example.test/" + n }),
                }));
            }
            else if (path.EndsWith(".txt", StringComparison.Ordinal))
                content = new StringContent(string.Join('\n', names.Select(n => (WrongSum ? new string('0', 64) : Convert.ToHexStringLower(SHA256.HashData(zip))) + "  " + n)));
            else
            {
                Downloads++;
                content = new ByteArrayContent(zip);
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    [Fact] // S31
    public Task The_tunnel_program_is_kept_up_to_date_and_a_bad_download_leaves_the_one_there() => Ui.Run(async () =>
    {
        var cancel = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("webignite-tunnel-").FullName;
        try
        {
            using var app = new TestApp();
            using var web = new Releases();
            using var tunnel = new ChatGptTunnelRunner(app.Services.Settings, new MemorySecretStore(), web, Path.Combine(root, "tunnel"));
            Assert.True(await tunnel.TryNewestAsync(cancel));
            Assert.Equal("v0.0.1", tunnel.InstalledRelease);
            Assert.False(await tunnel.TryNewestAsync(cancel)); // the same one isn't downloaded again
            Assert.Equal(1, web.Downloads);

            web.Tag = "v0.0.2";
            web.WrongSum = true;
            Assert.False(await tunnel.TryNewestAsync(cancel));
            Assert.Equal("v0.0.1", tunnel.InstalledRelease);
            web.WrongSum = false;
            web.Unreachable = true;
            Assert.False(await tunnel.TryNewestAsync(cancel));
            Assert.Equal("v0.0.1", await File.ReadAllTextAsync(tunnel.InstalledProgram!, cancel));

            web.Unreachable = false;
            Assert.True(await tunnel.TryNewestAsync(cancel));
            Assert.Equal("v0.0.2", await File.ReadAllTextAsync(tunnel.InstalledProgram!, cancel));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    });

    [Fact]
    public Task A_restore_taken_back_leaves_the_data_as_it_is_at_the_next_start() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Services.Settings.Backups = app.Services.Settings.Backups with { Folder = Path.Combine(DataPaths.Root(), "backups") };
        using var settings = new SettingsViewModel(app.Services) { NewBackupPassword = "karoo rooibos", RepeatBackupPassword = "karoo rooibos" };
        await settings.SaveBackupPasswordCommand.ExecuteAsync(null);
        var file = Backups.List(app.Services.BackupFolder)[0].Path;
        Task Unlock()
        {
            settings.ChooseRestoreFile(file);
            settings.RestorePassword = "karoo rooibos";
            return settings.RestoreCommand.ExecuteAsync(null);
        }

        // Cancelled while it is still being unlocked: it doesn't wait for the next start.
        var unlocking = Unlock();
        settings.CancelRestoreCommand.Execute(null);
        await unlocking;
        Assert.Equal((false, false), (settings.RestoreReady, Backups.HasPending(DataPaths.Root())));

        // Unlocked, it says so again when Settings is opened later, and can still be taken back.
        await Unlock();
        Assert.True(settings.RestoreReady);
        using var later = new SettingsViewModel(app.Services);
        Assert.True(later.RestoreReady);
        Assert.Contains("next start", later.BackupMessage, StringComparison.Ordinal);
        later.DontRestoreCommand.Execute(null);
        Assert.Equal((false, false), (later.RestoreReady, Backups.HasPending(DataPaths.Root())));
    });

    [Fact] // S32
    public Task A_new_backup_password_is_still_said_after_the_backup_it_makes() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Services.Settings.Backups = app.Services.Settings.Backups with { Folder = Path.Combine(DataPaths.Root(), "backups") };
        using var settings = new SettingsViewModel(app.Services) { NewBackupPassword = "karoo rooibos", RepeatBackupPassword = "karoo rooibos" };
        await settings.SaveBackupPasswordCommand.ExecuteAsync(null);
        Assert.StartsWith("Saved. Write this password down", settings.BackupMessage, StringComparison.Ordinal);
        Assert.EndsWith("Backed up.", settings.BackupMessage, StringComparison.Ordinal);
        Assert.Contains(" (" + Environment.MachineName[..1], Path.GetFileName(Backups.List(app.Services.BackupFolder)[0].Path), StringComparison.Ordinal);
    });
}
