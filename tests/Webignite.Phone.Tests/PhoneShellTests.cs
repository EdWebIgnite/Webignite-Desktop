using Webignite.Core.Mail;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Tests;

public sealed class PhoneShellTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(2));

    /// <summary>What "GitHub" answers the update check with: nothing newer, unless a test says otherwise.</summary>
    private string Releases { get; set; } = "[]";

    private readonly StandInPhone phone = new();
    private readonly PhoneShell shell;

    public PhoneShellTests()
    {
        shell = new PhoneShell(new PhoneServices(phone, new FixedClock(Now)) { FetchReleases = _ => Task.FromResult(Releases) });
    }

    /// <summary>A mailbox on a server nothing listens on, so anything that goes to it fails at once.</summary>
    private static MailAccount Mailbox(string address) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        DisplayName = "Eddie",
        Address = address,
        ImapHost = "127.0.0.1",
        ImapPort = 1,
        SmtpHost = "127.0.0.1",
        SmtpPort = 1,
    };

    private const string Newer = """
        [{"tag_name":"v0.2.900","name":"Ignis 0.2.900","prerelease":false,"assets":[{"name":"WebigniteDesktop-win-Setup.exe","browser_download_url":"https://github.com/EdWebIgnite/Webignite-Desktop/releases/download/v0.2.900/x.exe"}]},
         {"tag_name":"phone-12","name":"Ignis 0.1.12","prerelease":true,"assets":[{"name":"za.co.webignite.ignis-Signed.apk","browser_download_url":"https://github.com/EdWebIgnite/Webignite-Desktop/releases/download/phone-12/za.co.webignite.ignis-Signed.apk"}]}]
        """;

    [Fact]
    public async Task News_of_a_newer_ignis_never_takes_the_place_of_a_note_that_offers_undo()
    {
        Releases = Newer;
        shell.Start();
        // GitHub answers whenever it does, which may be just after something was deleted.
        var undo = shell.Tell("Draft deleted.", actionText: "Undo", action: () => Task.CompletedTask);

        await shell.CheckForUpdateAsync(now: true, cancel: TestContext.Current.CancellationToken);

        Assert.Same(undo, shell.Note);
        // Mailboxes offers it all the same.
        Assert.True(shell.HasUpdate);
    }

    [Fact]
    public async Task A_newer_ignis_on_github_is_offered_once_and_get_it_downloads_it_in_the_browser()
    {
        Releases = Newer;
        shell.Start();
        await shell.CheckForUpdateAsync(cancel: TestContext.Current.CancellationToken);
        Assert.True(shell.HasUpdate);
        Assert.Equal("A newer Ignis is ready: Ignis 0.1.12.", shell.UpdateText);
        Assert.Equal("Get it", shell.Note!.ActionText);
        await shell.Note.Act();
        Assert.Equal("https://github.com/EdWebIgnite/Webignite-Desktop/releases/download/phone-12/za.co.webignite.ignis-Signed.apk", Assert.Single(phone.Links).AbsoluteUri);

        var mailboxes = new MailboxesViewModel(shell);
        shell.Go(mailboxes);
        Assert.True(mailboxes.HasUpdate);
        Assert.Equal("Ignis 0.1.10", mailboxes.Version);
    }

    [Fact]
    public async Task The_update_check_looks_at_most_every_twelve_hours_and_says_nothing_when_this_is_the_newest()
    {
        var asked = 0;
        shell.Services.FetchReleases = _ =>
        {
            asked++;
            return Task.FromResult(Newer);
        };
        phone.Version = 12;
        await shell.CheckForUpdateAsync(cancel: TestContext.Current.CancellationToken);
        await shell.CheckForUpdateAsync(cancel: TestContext.Current.CancellationToken);
        Assert.Equal(1, asked);
        Assert.False(shell.HasUpdate);
        Assert.Null(shell.Note);
    }

    [Fact]
    public async Task No_signal_for_the_update_check_is_tried_again_next_time()
    {
        var asked = 0;
        shell.Services.FetchReleases = _ =>
        {
            asked++;
            throw new HttpRequestException("No signal");
        };
        await shell.CheckForUpdateAsync(cancel: TestContext.Current.CancellationToken);
        await shell.CheckForUpdateAsync(cancel: TestContext.Current.CancellationToken);
        Assert.Equal(2, asked);
        Assert.False(shell.HasUpdate);
    }

    [Fact]
    public async Task The_look_for_new_mail_tells_only_about_unread_mail_newer_than_what_was_seen()
    {
        var account = Mailbox("eddie@webignite.co.za");
        var store = shell.Services.Store;
        store.SaveMailAccount(account);
        MailSummary Mail(uint uid, bool seen) => new()
        {
            AccountId = account.Id, Folder = "INBOX", Uid = uid, Seen = seen, Subject = "Mail " + uid,
            From = new MailPerson("Leah", "leah@kendal.co.za"), Date = Now,
        };
        store.SaveMailSummaries([Mail(1, false), Mail(2, true)]);

        // The inbox shown in the app counts as seen; the server can't be reached here, so nothing new is told.
        PhoneMailCheck.Seen(shell.Services, account, "INBOX");
        store.SaveMailSummaries([Mail(3, false), Mail(4, true)]);
        Assert.Empty(await PhoneMailCheck.RunAsync(shell.Services, TestContext.Current.CancellationToken));
        Assert.Contains(PhoneBackground.Problems, p => p.Contains("eddie@webignite.co.za", StringComparison.Ordinal));
    }

    [Fact]
    public void A_tapped_notification_opens_the_mail_over_its_inbox_or_just_the_inbox()
    {
        var store = shell.Services.Store;
        var account = store.SaveMailAccount(Mailbox("eddie@webignite.co.za"));
        store.SaveMailSummaries([new MailSummary { AccountId = account.Id, Folder = "INBOX", Uid = 7, Subject = "Contact form broken", Date = Now }]);
        shell.Start();

        shell.Open(new Core.Phone.MailTarget(account.Id, "INBOX", 7));
        Assert.Equal("Contact form broken", Assert.IsType<ReaderViewModel>(shell.Current).Subject);
        Assert.True(shell.Back());
        Assert.IsType<MailListViewModel>(shell.Current);

        shell.Open(new Core.Phone.MailTarget(account.Id, "INBOX", null));
        Assert.IsType<MailListViewModel>(shell.Current);
        Assert.False(shell.CanGoBack);

        shell.Open(new Core.Phone.MailTarget("gone", "INBOX", 7));
        Assert.IsType<MailListViewModel>(shell.Current);
    }

    [Fact]
    public async Task Settings_switch_a_mailboxs_notifications_save_its_signature_and_remove_it_after_a_yes()
    {
        var store = shell.Services.Store;
        var account = store.SaveMailAccount(Mailbox("eddie@webignite.co.za") with { Signature = "Eddie" });
        shell.Start();
        var settings = new SettingsViewModel(shell);
        shell.Go(settings);
        var box = Assert.Single(settings.Mailboxes);

        Assert.True(box.Tells);
        box.Tells = false;
        Assert.False(PhoneMailCheck.Tells(shell.Services, account.Id));
        Assert.Empty(await PhoneMailCheck.RunAsync(shell.Services, TestContext.Current.CancellationToken));
        Assert.DoesNotContain(PhoneBackground.Problems, p => p.Contains(account.Id, StringComparison.Ordinal));
        box.Tells = true;
        Assert.True(PhoneMailCheck.Tells(shell.Services, account.Id));

        Assert.False(box.SignatureChanged);
        box.Signature = "Eddie\r\nWebignite\n";
        Assert.True(box.SignatureChanged);
        box.SaveSignatureCommand.Execute(null);
        Assert.Equal("Eddie\nWebignite", store.ListMailAccounts().Single().Signature);
        Assert.False(box.SignatureChanged);

        box.RemoveCommand.Execute(null);
        Assert.True(box.AskingToRemove);
        box.KeepItCommand.Execute(null);
        Assert.Single(store.ListMailAccounts());
        box.RemoveCommand.Execute(null);
        await box.ConfirmRemoveCommand.ExecuteAsync(null);
        Assert.Empty(store.ListMailAccounts());
        Assert.IsType<WelcomeViewModel>(shell.Current);
    }

    [Fact]
    public async Task Settings_look_for_a_newer_ignis_straight_away()
    {
        phone.Version = 12;
        Releases = Newer;
        shell.Start();
        var settings = new SettingsViewModel(shell);
        Assert.Equal("Ignis 0.1.12", settings.Version);
        await settings.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.Equal("This is the newest Ignis.", settings.UpdateNote);

        phone.Version = 11;
        await settings.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.True(settings.HasUpdate);

        shell.Services.FetchReleases = _ => throw new HttpRequestException("No signal");
        await settings.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.StartsWith("Couldn't reach GitHub", settings.UpdateNote, StringComparison.Ordinal);
    }

    [Fact]
    public void Light_or_dark_follows_the_phone_until_picked_and_the_pick_is_kept()
    {
        shell.Start();
        var settings = new SettingsViewModel(shell);
        Assert.True(settings.LooksAsThePhone);
        Assert.Equal(Avalonia.Styling.ThemeVariant.Default, PhoneLooks.Variant(settings.Look));

        settings.LooksDark = true;
        Assert.Equal(PhoneLook.Dark, PhoneLooks.Get(shell.Services));
        Assert.True(new SettingsViewModel(shell).LooksDark);
        Assert.False(settings.LooksAsThePhone);

        settings.LooksLight = false; // a radio button being unticked as another is ticked changes nothing by itself
        Assert.Equal(PhoneLook.Dark, settings.Look);
        settings.LooksAsThePhone = true;
        Assert.Equal(PhoneLook.AsThePhone, PhoneLooks.Get(shell.Services));
    }

    [Fact]
    public void Colours_and_style_start_blue_and_bright_and_a_pick_is_kept()
    {
        shell.Start();
        var settings = new SettingsViewModel(shell);
        settings.ShownAsync();
        Assert.Equal(PhoneColours.Blue, settings.Colours.Single(c => c.IsPicked).Colours);
        Assert.True(settings.IsBright);
        Assert.Equal(Enum.GetValues<PhoneColours>(), settings.Colours.Select(c => c.Colours));

        settings.PickColoursCommand.Execute(settings.Colours.Single(c => c.Name == "Black and white"));
        settings.PickStyleCommand.Execute(PhoneStyle.Airy);

        Assert.Equal(PhoneColours.BlackAndWhite, PhoneLooks.Colours(shell.Services));
        var again = new SettingsViewModel(shell);
        again.ShownAsync();
        Assert.Equal(PhoneColours.BlackAndWhite, again.Colours.Single(c => c.IsPicked).Colours);
        Assert.True(again.IsAiry && !again.IsBright && !again.IsClassic);
    }

    [Fact]
    public void With_no_mailbox_it_opens_on_the_welcome_screen_unlocked_on_a_phone_with_no_lock()
    {
        shell.Start();
        Assert.IsType<WelcomeViewModel>(shell.Current);
        Assert.False(shell.IsLocked);
        Assert.False(shell.CanGoBack);
        Assert.False(shell.Back());
    }

    [Fact]
    public async Task On_a_phone_with_a_lock_everything_but_the_money_opens_without_it()
    {
        phone.CanLock = true;
        phone.LetsIn = false;
        shell.Start();
        Assert.IsType<WelcomeViewModel>(shell.Current);
        Assert.False(shell.IsLocked);
        shell.ShowMyDayCommand.Execute(null);
        Assert.False(shell.IsLocked);
        shell.ShowCalendarCommand.Execute(null);
        Assert.False(shell.IsLocked);
        shell.ShowClientsCommand.Execute(null);
        Assert.False(shell.IsLocked);
        Assert.Equal(0, phone.UnlockAsks);

        shell.ShowBillingCommand.Execute(null);
        Assert.True(shell.IsLocked);
        await shell.Lock!.Unlock();
        Assert.True(shell.IsLocked);
        Assert.Contains("Still locked", shell.Lock!.Note, StringComparison.Ordinal);

        // Back and the tabs lead away from it, and an invoice opened from elsewhere asks too.
        Assert.True(shell.Back());
        Assert.False(shell.IsLocked);
        shell.Go(new DocumentViewModel(shell, "any"));
        Assert.True(shell.IsLocked);

        phone.LetsIn = true;
        await shell.Lock!.Unlock();
        Assert.False(shell.IsLocked);
        shell.ShowBillingCommand.Execute(null);
        Assert.False(shell.IsLocked);
    }

    [Fact]
    public async Task The_money_locks_again_after_five_minutes_away_and_the_rest_carries_on()
    {
        phone.CanLock = true;
        shell.Start();
        shell.ShowBillingCommand.Execute(null);
        await shell.Lock!.Unlock();

        shell.WentAway(Now);
        shell.CameBack(Now.AddMinutes(2));
        Assert.False(shell.IsLocked);

        shell.WentAway(Now);
        shell.CameBack(Now.AddMinutes(6));
        Assert.True(shell.IsLocked);
        await shell.Lock!.Unlock();
        Assert.IsType<BillingViewModel>(shell.Current);
        Assert.False(shell.IsLocked);

        // Away on another screen: nothing asks until the money is opened.
        shell.Home();
        shell.WentAway(Now);
        shell.CameBack(Now.AddMinutes(6));
        Assert.False(shell.IsLocked);
        Assert.True(shell.MoneyIsLocked);
        shell.ShowBillingCommand.Execute(null);
        Assert.True(shell.IsLocked);
    }

    [Fact]
    public async Task A_mailbox_from_the_pc_is_added_with_the_code_and_opens_its_inbox()
    {
        shell.Start();
        var scan = new ScanMailboxViewModel(shell) { Test = (account, _) => Task.FromResult(new MailChecked(account)) };
        shell.Go(scan);

        phone.NextScan = "https://example.com";
        await scan.Scan();
        Assert.False(scan.HasScanned);
        Assert.True(scan.MessageIsProblem);

        var made = MailboxTransfer.Make(Mailbox("eddie@webignite.example"), "s3cret", Now);
        phone.NextScan = made.Payload;
        await scan.Scan();
        Assert.True(scan.HasScanned);

        scan.Code = "ABCDEFGH";
        await scan.Add();
        Assert.Contains("doesn't fit", scan.Message, StringComparison.Ordinal);

        scan.Code = made.Code;
        await scan.Add();
        var account = Assert.Single(shell.Services.Store.ListMailAccounts());
        Assert.Equal("eddie@webignite.example", account.Address);
        Assert.Equal("s3cret", phone.Secrets.Read(Webignite.Mail.MailService.SecretName(account)));
        var list = Assert.IsType<MailListViewModel>(shell.Current);
        Assert.Equal(account.Id, list.Account.Id);
        Assert.False(shell.CanGoBack);
        Assert.True(shell.ShowsMailboxes);
    }

    [Fact]
    public async Task A_typed_mailbox_the_server_turns_down_is_not_kept()
    {
        shell.Start();
        var typed = new TypeMailboxViewModel(shell) { Test = (account, _) => Task.FromResult(new MailChecked(account, "The password was turned down.", Refused: true)) };
        shell.Go(typed);
        typed.Address = "eddie@webignite.example";
        await typed.Add();
        Assert.Contains("password", typed.Message, StringComparison.Ordinal);

        typed.Password = "pw";
        await typed.Add();
        Assert.Equal("The password was turned down.", typed.Message);
        Assert.True(typed.ShowServers);
        Assert.Empty(shell.Services.Store.ListMailAccounts());
    }

    [Fact]
    public async Task A_typed_iCloud_mailbox_gets_Apples_servers_and_is_kept_as_it_signed_in()
    {
        shell.Start();
        // Apple's incoming server took the part before the @, and its outgoing one the whole address. The mailbox is
        // kept on a server that isn't there: the phone fetches a new mailbox's folders, and no test signs in to Apple.
        var typed = new TypeMailboxViewModel(shell)
        {
            Test = (account, password) => Task.FromResult(password == "abcd-efgh-ijkl-mnop"
                ? new MailChecked(account with { UserName = "thandi", SmtpUserName = account.Address, ImapHost = "127.0.0.1", ImapPort = 1 })
                : new MailChecked(account, "The mail server didn't accept the password.", Refused: true)),
        };
        shell.Go(typed);
        typed.Address = "thandi@icloud.com";
        Assert.Equal(("imap.mail.me.com", "993", "smtp.mail.me.com", "587"), (typed.ImapHost, typed.ImapPort, typed.SmtpHost, typed.SmtpPort));
        Assert.Equal("App password", typed.PasswordLabel);
        Assert.Contains("app-specific password", typed.Help, StringComparison.Ordinal);

        // Her everyday Apple password is turned down, and the note says what Apple wants.
        typed.Password = "everyday";
        await typed.Add();
        Assert.StartsWith("The mail server didn't accept the password. Apple wants an app-specific password", typed.Message, StringComparison.Ordinal);
        Assert.Empty(shell.Services.Store.ListMailAccounts());

        typed.Password = "abcd-efgh-ijkl-mnop";
        await typed.Add();
        var kept = Assert.Single(shell.Services.Store.ListMailAccounts());
        Assert.Equal(("thandi", "thandi@icloud.com"), (kept.SignInName, kept.SmtpSignInName));

        // An address on a domain of her own goes back to the usual guess, with nothing to know first.
        var other = new TypeMailboxViewModel(shell);
        other.Address = "thandi@karoocoffee.co.za";
        Assert.Equal(("mail.karoocoffee.co.za", "993", "smtp.karoocoffee.co.za", "465", "Password", false),
            (other.ImapHost, other.ImapPort, other.SmtpHost, other.SmtpPort, other.PasswordLabel, other.HasHelp));

        // Microsoft's mail takes no password: the phone says to add it on the PC, which sends it on.
        other.Address = "thandi@outlook.com";
        Assert.Equal(MailProviders.MicrosoftOnPhoneHelp, other.Help);
    }

    [Fact]
    public async Task The_inbox_shows_the_mail_on_the_phone_and_a_mail_opens_from_what_was_fetched()
    {
        var account = shell.Services.Store.SaveMailAccount(Mailbox("eddie@webignite.example"));
        phone.Secrets.Write(Webignite.Mail.MailService.SecretName(account), "pw");
        shell.Services.Store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox });
        var summary = new MailSummary
        {
            AccountId = account.Id,
            Folder = "INBOX",
            Uid = 7,
            Date = Now.AddHours(-1),
            From = new MailPerson("Leah Green", "leah@greenway.example"),
            To = [new MailPerson("Eddie", "eddie@webignite.example")],
            Subject = "Contact form broken",
            Preview = "Hi Eddie, the form on the contact page",
        };
        shell.Services.Store.SaveMailSummaries([summary]);
        shell.Services.Store.SaveMailBody(account.Id, "INBOX", 7, System.Text.Encoding.UTF8.GetBytes(
            "From: Leah Green <leah@greenway.example>\r\nTo: eddie@webignite.example\r\nSubject: Contact form broken\r\n" +
            "Content-Type: text/plain; charset=utf-8\r\n\r\nHi Eddie, the form on the contact page sends nothing.\r\n"));

        shell.Start();
        var list = Assert.IsType<MailListViewModel>(shell.Current);
        while (list.IsBusy)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        await list.Refresh();
        Assert.Equal("Inbox", list.Title);
        Assert.True(list.MessageIsProblem);
        var row = Assert.Single(list.Mail);
        Assert.Equal("Leah Green", row.From);
        Assert.True(row.Unread);
        Assert.Contains("8:00", row.When, StringComparison.Ordinal);

        list.OpenCommand.Execute(row);
        var reader = Assert.IsType<ReaderViewModel>(shell.Current);
        await reader.ShownAsync();
        Assert.Contains("sends nothing", reader.Html, StringComparison.Ordinal);
        Assert.Equal("Leah Green", reader.From);
        Assert.True(shell.Back());
        Assert.Same(list, shell.Current);
    }

    [Fact]
    public async Task The_mailboxes_screen_lists_each_mailbox_with_its_folders_and_opens_one()
    {
        var account = shell.Services.Store.SaveMailAccount(Mailbox("eddie@webignite.example"));
        shell.Services.Store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox, Unread = 3 });
        shell.Services.Store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "INBOX/Clients", Name = "Clients" });
        shell.Start();
        shell.OpenMailboxesCommand.Execute(null);
        var boxes = Assert.IsType<MailboxesViewModel>(shell.Current);
        await boxes.Reading;
        await boxes.ShownAsync();
        var group = Assert.Single(boxes.Mailboxes);
        Assert.Equal(["Inbox", "Clients"], group.Folders.Select(f => f.Name));
        Assert.Equal("3", group.Folders[0].Unread);

        boxes.OpenCommand.Execute(group.Folders[1]);
        var list = Assert.IsType<MailListViewModel>(shell.Current);
        Assert.Equal("INBOX/Clients", list.Path);
        Assert.False(shell.CanGoBack);
    }

    [Fact]
    public async Task Closing_the_app_while_a_screen_puts_another_up_doesnt_fail()
    {
        shell.Start();
        shell.Go(new PutsItselfBack(shell));
        shell.Go(new PutsItselfBack(shell));
        await shell.DisposeAsync();
        Assert.Null(Record.Exception(() => shell.Go(new PutsItselfBack(shell))));
    }

    /// <summary>A screen that asks to be shown again as it closes, as a mail that couldn't be kept in Drafts does.</summary>
    private sealed class PutsItselfBack(PhoneShell shell) : PhonePage(shell)
    {
        public override string Title => "Mail";

        public override void Closed() => Shell.Go(this);
    }

    public async ValueTask DisposeAsync()
    {
        await shell.DisposeAsync();
        phone.Dispose();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.CreateCustomTimeZone("SAST", TimeSpan.FromHours(2), "SAST", "SAST");
    }
}
