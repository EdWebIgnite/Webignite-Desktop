using Webignite.Core.Mail;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Tests;

/// <summary>The lock on the money in the corners the first tests left: a phone whose own lock is taken off, a quote's or invoice's mail, and a look for a newer Ignis that a Wi-Fi sign-in page answers.</summary>
public sealed class PhoneLockTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(2));

    private string Releases { get; set; } = "[]";

    private readonly StandInPhone phone = new();
    private readonly PhoneShell shell;

    public PhoneLockTests()
    {
        shell = new PhoneShell(new PhoneServices(phone, new FixedClock(Now)) { FetchReleases = _ => Task.FromResult(Releases) })
        {
            Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel),
        };
    }

    public async ValueTask DisposeAsync()
    {
        await shell.DisposeAsync();
        phone.Dispose();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static MailAccount Mailbox() => new()
    {
        Id = Guid.NewGuid().ToString("N"), DisplayName = "Eddie", Address = "eddie@webignite.example", ImapHost = "127.0.0.1", ImapPort = 1, SmtpHost = "127.0.0.1", SmtpPort = 1,
    };

    [Fact] // S11
    public async Task With_the_phones_own_lock_taken_off_the_money_opens_rather_than_staying_locked_for_good()
    {
        phone.CanLock = true;
        shell.Start();
        shell.ShowBillingCommand.Execute(null);
        Assert.True(shell.IsLocked);

        // The screen lock is removed in Android's settings: its prompt can only ever answer no from here on.
        phone.CanLock = false;
        phone.LetsIn = false;
        await shell.Lock!.Unlock();
        Assert.False(shell.IsLocked);
        Assert.False(shell.MoneyIsLocked);
        Assert.Equal(0, phone.UnlockAsks);
    }

    [Fact] // S11
    public void Coming_back_to_ignis_after_the_phones_lock_was_taken_off_opens_the_money()
    {
        phone.CanLock = true;
        shell.Start();
        shell.ShowBillingCommand.Execute(null);
        Assert.True(shell.IsLocked);

        phone.CanLock = false;
        phone.LetsIn = false;
        shell.WentAway(Now);
        shell.CameBack(Now.AddMinutes(1));
        Assert.False(shell.IsLocked);
        Assert.False(shell.MoneyIsLocked);
        Assert.Equal(0, phone.UnlockAsks);
    }

    [Fact] // S11
    public async Task A_phone_that_still_has_its_lock_keeps_asking()
    {
        phone.CanLock = true;
        phone.LetsIn = false;
        shell.Start();
        shell.ShowBillingCommand.Execute(null);
        shell.WentAway(Now);
        shell.CameBack(Now.AddMinutes(1));
        Assert.True(shell.IsLocked);
        await shell.Lock!.Unlock();
        Assert.True(shell.IsLocked);
        Assert.Equal(1, phone.UnlockAsks);
    }

    [Fact] // S12
    public async Task A_mail_written_from_a_quote_or_invoice_waits_for_the_fingerprint_and_any_other_mail_does_not()
    {
        phone.CanLock = true;
        var account = shell.Services.Store.SaveMailAccount(Mailbox());
        shell.Start();
        var invoice = new ComposeViewModel(shell, account, new OutgoingMail { AccountId = account.Id, Subject = "Invoice INV-0107", Body = "R 2 725.00 is due on 20 December." },
            files: [new PickedFile("INV-0107.pdf", [1, 2, 3])], sent: _ => { });
        Assert.True(invoice.IsMoney);
        shell.Go(invoice);
        Assert.True(shell.IsLocked);
        await shell.Lock!.Unlock();
        Assert.False(shell.IsLocked);
        Assert.True(shell.ShowsMoney);

        // Left open and come back to after five minutes, it is locked again like the invoice it came from.
        shell.WentAway(Now);
        shell.CameBack(Now.AddMinutes(6));
        Assert.True(shell.IsLocked);
        Assert.False(shell.ShowsMoney);
        Assert.Same(invoice, shell.Current);
        await shell.Lock!.Unlock();
        Assert.False(shell.IsLocked);

        // Any other mail is only mail.
        var mail = new ComposeViewModel(shell, account, new OutgoingMail { AccountId = account.Id, Subject = "Lunch" });
        Assert.False(mail.IsMoney);
        shell.Go(mail);
        shell.WentAway(Now);
        shell.CameBack(Now.AddMinutes(6));
        Assert.False(shell.IsLocked);
        Assert.True(shell.MoneyIsLocked);
    }

    [Fact] // S8
    public async Task An_answer_that_isnt_githubs_list_counts_as_not_reached_and_doesnt_put_the_next_look_off()
    {
        // A Wi-Fi network's sign-in page, answering for every address.
        Releases = "<html><body>Sign in to Airport Wi-Fi</body></html>";
        shell.Start();
        Assert.False(await shell.CheckForUpdateAsync(cancel: TestContext.Current.CancellationToken));
        Assert.Null(shell.Services.Store.GetSetting<DateTimeOffset?>("phone-update-checked"));

        var settings = new SettingsViewModel(shell);
        shell.Go(settings);
        await settings.CheckForUpdatesCommand.ExecuteAsync(null);
        Assert.Equal("Couldn't reach GitHub to look. Check the phone's connection and try again.", settings.UpdateNote);

        // Through the sign-in page, the very next look finds it.
        Releases = """
            [{"tag_name":"phone-12","name":"Ignis 0.1.12","prerelease":true,"assets":[{"name":"za.co.webignite.ignis-Signed.apk","browser_download_url":"https://github.com/EdWebIgnite/Webignite-Desktop/releases/download/phone-12/za.co.webignite.ignis-Signed.apk"}]}]
            """;
        Assert.True(await shell.CheckForUpdateAsync(cancel: TestContext.Current.CancellationToken));
        Assert.True(shell.HasUpdate);
    }
}
