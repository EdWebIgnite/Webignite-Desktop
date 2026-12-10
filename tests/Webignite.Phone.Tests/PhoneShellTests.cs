using Webignite.Core.Mail;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Tests;

public sealed class PhoneShellTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(2));

    private readonly StandInPhone phone = new();
    private readonly PhoneShell shell;

    public PhoneShellTests()
    {
        shell = new PhoneShell(new PhoneServices(phone, new FixedClock(Now)));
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
    public async Task On_a_phone_with_a_lock_it_opens_locked_and_unlocks_with_the_fingerprint()
    {
        phone.CanLock = true;
        phone.LetsIn = false;
        shell.Start();
        Assert.True(shell.IsLocked);
        await shell.Lock!.Unlock();
        Assert.True(shell.IsLocked);
        Assert.Contains("Still locked", shell.Lock!.Note, StringComparison.Ordinal);

        phone.LetsIn = true;
        await shell.Lock.Unlock();
        Assert.False(shell.IsLocked);
        Assert.IsType<WelcomeViewModel>(shell.Current);
    }

    [Fact]
    public async Task It_locks_again_after_five_minutes_away_and_comes_back_to_the_same_screen()
    {
        phone.CanLock = true;
        shell.Start();
        await shell.Lock!.Unlock();
        shell.Go(new TypeMailboxViewModel(shell));

        shell.WentAway(Now);
        shell.CameBack(Now.AddMinutes(2));
        Assert.False(shell.IsLocked);

        shell.WentAway(Now);
        shell.CameBack(Now.AddMinutes(6));
        Assert.True(shell.IsLocked);
        Assert.False(shell.Back());
        await shell.Lock!.Unlock();
        Assert.IsType<TypeMailboxViewModel>(shell.Current);
        Assert.True(shell.Back());
        Assert.IsType<WelcomeViewModel>(shell.Current);
    }

    [Fact]
    public async Task A_mailbox_from_the_pc_is_added_with_the_code_and_opens_its_inbox()
    {
        shell.Start();
        var scan = new ScanMailboxViewModel(shell) { Test = (_, _) => Task.FromResult<string?>(null) };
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
        var typed = new TypeMailboxViewModel(shell) { Test = (_, _) => Task.FromResult<string?>("The password was turned down.") };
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
