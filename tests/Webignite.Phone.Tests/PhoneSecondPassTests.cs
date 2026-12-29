using System.Text;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Tests;

/// <summary>The phone's part of the second pass of docs/bug-review.md, against a mail server nothing listens on.</summary>
public sealed class PhoneSecondPassTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(2));

    private readonly StandInPhone phone = new();
    private readonly PhoneShell shell;
    private readonly MailAccount account;
    private readonly MovingClock clock = new();
    private string releases = "[]";

    public PhoneSecondPassTests()
    {
        shell = NewShell();
        account = shell.Services.Store.SaveMailAccount(Mailbox("eddie@webignite.example"));
        phone.Secrets.Write(Webignite.Mail.MailService.SecretName(account), "pw");
        var store = shell.Services.Store;
        store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox });
        store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "Drafts", Name = "Drafts", Role = FolderRole.Drafts });
        store.SaveMailSummaries([Summary(7, seen: true), Summary(8, seen: true)]);
        store.SaveMailBody(account.Id, "INBOX", 7, Encoding.UTF8.GetBytes(
            "From: Leah Green <leah@greenway.example>\r\nTo: eddie@webignite.example\r\nSubject: Mail 7\r\n" +
            "Date: Thu, 10 Dec 2026 06:00:00 +0000\r\nMessage-ID: <7@greenway.example>\r\nMIME-Version: 1.0\r\n" +
            "Content-Type: text/plain; charset=utf-8\r\n\r\nHi Eddie.\r\n"));
        shell.Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel);
    }

    private PhoneShell NewShell() => new(new PhoneServices(phone, clock) { FetchReleases = _ => Task.FromResult(releases) });

    private static MailAccount Mailbox(string address) => new()
    {
        Id = Guid.NewGuid().ToString("N"), DisplayName = "Eddie", Address = address, ImapHost = "127.0.0.1", ImapPort = 1, SmtpHost = "127.0.0.1", SmtpPort = 1, Signature = "Eddie",
    };

    private MailSummary Summary(uint uid, bool seen) => new()
    {
        AccountId = account.Id, Folder = "INBOX", Uid = uid, Date = Now.AddHours(-uid), From = new MailPerson("Leah Green", "leah@greenway.example"),
        To = [new MailPerson("Eddie", "eddie@webignite.example")], Subject = "Mail " + uid, Seen = seen,
    };

    private async Task<MailListViewModel> Inbox()
    {
        shell.Start();
        var list = Assert.IsType<MailListViewModel>(shell.Current);
        await Until(() => !list.IsBusy);
        return list;
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 3000 && !done(); i++)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(done());
    }

    [Fact] // X59
    public async Task A_link_nothing_on_the_phone_opens_says_so()
    {
        await Inbox();
        phone.OpensLinks = false;
        shell.OpenLink(new Uri("tel:0123456789"));
        Assert.Equal("Nothing on this phone can open that link.", shell.Note!.Text);
        Assert.Empty(phone.Links);
    }

    [Fact] // X85
    public async Task A_mail_address_tapped_in_a_mail_starts_a_mail_here()
    {
        await Inbox();
        shell.OpenLink(new Uri("mailto:orders@greenway.example?subject=Reorder"));
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        Assert.Contains("orders@greenway.example", mail.To, StringComparison.Ordinal);
        Assert.Equal("Reorder", mail.Subject);
        Assert.Empty(phone.Links);
        shell.OpenLink(new Uri("https://greenway.example/"));
        Assert.Equal("https://greenway.example/", Assert.Single(phone.Links).AbsoluteUri);
    }

    [Fact] // X59
    public async Task A_file_that_cant_be_read_says_so_and_the_mail_stays()
    {
        await Inbox();
        shell.OpenLink(new Uri("mailto:orders@greenway.example"));
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        phone.PickFails = true;
        await mail.AttachCommand.ExecuteAsync(null);
        Assert.StartsWith("That file couldn't be read", mail.Message, StringComparison.Ordinal);
        Assert.Same(mail, shell.Current);
    }

    [Fact] // X60
    public async Task Work_that_ends_late_doesnt_close_whatever_was_opened_meanwhile()
    {
        var list = await Inbox();
        await list.OpenCommand.ExecuteAsync(list.Mail.Single(m => m.Summary.Uid == 7));
        var reader = Assert.IsType<ReaderViewModel>(shell.Current);
        shell.OpenLink(new Uri("mailto:orders@greenway.example"));
        var mail = shell.Current;
        shell.Done(reader);
        Assert.Same(mail, shell.Current);
        Assert.False(shell.Has(reader));
        Assert.True(shell.Back());
        Assert.Same(list, shell.Current);
        // Already gone: nothing happens.
        shell.Done(reader);
        Assert.Same(list, shell.Current);
    }

    [Fact] // X57, X87
    public async Task A_mailbox_taken_off_stays_off_and_its_list_goes()
    {
        shell.Services.Store.SaveMailAccount(Mailbox("info@webignite.example"));
        var list = await Inbox();
        var address = list.Account.Address;
        shell.Services.Store.DeleteMailAccount(list.Account.Id);
        shell.Services.MailboxTakenOff(list.Account.Address);
        await list.ShownAsync();
        Assert.NotSame(list, shell.Current);
        Assert.Equal([address], shell.Services.Store.GetSetting<List<string>>("mailboxes-taken-off")!);
        // Put back by hand: the PC's copy counts again.
        shell.Services.MailboxAdded(address.ToUpperInvariant());
        Assert.Empty(shell.Services.Store.GetSetting<List<string>>("mailboxes-taken-off")!);
    }

    [Fact] // X84
    public void The_notification_keeps_the_earlier_unread_mail_while_it_is_up()
    {
        shell.Services.Store.SaveMailSummaries([Summary(9, seen: false), Summary(10, seen: false)]);
        ArrivedMail Mail(uint uid) => new(account.Id, account.Address, "INBOX", uid, "Leah Green", "Mail " + uid);
        Assert.Equal([9u], PhoneMailCheck.ToShow(shell.Services, [Mail(9)], stillUp: false).Select(m => m.Uid));
        Assert.Equal([10u, 9u], PhoneMailCheck.ToShow(shell.Services, [Mail(10)], stillUp: true).Select(m => m.Uid));
        shell.Services.Store.SaveMailSummaries([Summary(9, seen: true), Summary(11, seen: false)]);
        Assert.Equal([11u, 10u], PhoneMailCheck.ToShow(shell.Services, [Mail(11)], stillUp: true).Select(m => m.Uid));
        // Swiped away: only what is new.
        shell.Services.Store.SaveMailSummaries([Summary(12, seen: false)]);
        Assert.Equal([12u], PhoneMailCheck.ToShow(shell.Services, [Mail(12)], stillUp: false).Select(m => m.Uid));
    }

    [Fact] // X85
    public async Task The_address_book_has_clients_and_contacts_that_came_over()
    {
        shell.Services.Store.SaveClient(new Client { Id = "c1", Name = "Bosveld Builders", Email = "accounts@bosveld.example" });
        await Inbox();
        shell.OpenLink(new Uri("mailto:?subject=Hi"));
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        await mail.ShownAsync();
        mail.To = "bosv";
        await Until(() => mail.Suggestions.Count > 0);
        Assert.Contains(mail.Suggestions, s => s.Address == "accounts@bosveld.example");
    }

    [Fact] // X86
    public async Task An_update_found_before_ignis_was_closed_is_still_offered()
    {
        releases = """
            [{"tag_name":"phone-12","name":"Ignis 0.1.12","prerelease":true,"assets":[{"name":"za.co.webignite.ignis-Signed.apk","browser_download_url":"https://github.com/EdWebIgnite/Webignite-Desktop/releases/download/phone-12/za.co.webignite.ignis-Signed.apk"}]}]
            """;
        shell.Start();
        await shell.CheckForUpdateAsync(cancel: TestContext.Current.CancellationToken);
        Assert.True(shell.HasUpdate);
        shell.Services.FetchReleases = _ => throw new HttpRequestException("No signal");
        var again = new PhoneShell(shell.Services);
        again.Start();
        Assert.True(again.HasUpdate);
        phone.Version = 12;
        var updated = new PhoneShell(shell.Services);
        updated.Start();
        Assert.False(updated.HasUpdate);
    }

    [Fact] // X84
    public async Task Unlocked_after_a_while_away_it_looks_for_new_mail()
    {
        phone.CanLock = true;
        shell.Start();
        await shell.Lock!.Unlock();
        await Until(() => shell.Current is MailListViewModel { IsBusy: false });
        var list = (MailListViewModel)shell.Current!;
        var looks = 0;
        list.PropertyChanged += (_, e) => looks += e.PropertyName == nameof(list.IsBusy) && list.IsBusy ? 1 : 0;
        shell.WentAway(clock.Now);
        clock.Now = Now + PhoneLock.Away + TimeSpan.FromMinutes(1);
        shell.CameBack(clock.Now);
        Assert.True(shell.IsLocked);
        Assert.Equal(0, looks);
        await shell.Lock!.Unlock();
        await Until(() => looks > 0 && !list.IsBusy);
    }

    public async ValueTask DisposeAsync()
    {
        await shell.DisposeAsync();
        phone.Dispose();
    }

    private sealed class MovingClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = PhoneSecondPassTests.Now;
        public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.CreateCustomTimeZone("SAST", TimeSpan.FromHours(2), "SAST", "SAST");
    }
}
