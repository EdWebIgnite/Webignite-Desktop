using Webignite.Core.Mail;
using Webignite.Core.Web;
using Webignite.Data;
using Webignite.Desktop.ViewModels;
using Webignite.Mail;
using Webignite.Services;
using Webignite.Xero.Auth;

namespace Webignite.Desktop.Tests;

/// <summary>Adding a mailbox: the mail service picked or worked out from the address, and what is kept once it signed in.</summary>
public sealed class MailSetupTests
{
    // The app with a pretend internet for looking up who takes in a domain's mail: each domain's MX hosts, or offline.
    private static (AppServices Services, MailSetupViewModel Setup, List<string> Asked) Open(TestApp app, Dictionary<string, string[]>? mx = null)
    {
        var asked = new List<string>();
        var dns = new DnsClient(
            (_, question, _) =>
            {
                var name = mx?.Keys.FirstOrDefault(k => question.AsSpan().IndexOf(Labels(k)) >= 0);
                asked.Add(name ?? "?");
                return name is null
                    ? Task.FromException<byte[]>(new HttpRequestException("offline"))
                    : Task.FromResult(Reply(name, mx![name]));
            },
            (_, _, _) => Task.FromException<byte[]>(new System.Net.Sockets.SocketException()));
        var services = new AppServices(app.Store) { Secrets = new MemorySecretStore(), TokenStore = new MemoryTokenStore(), Dns = dns };
        // No watch on the inbox: a saved mailbox here has a real service's servers, and nothing in a test signs in to those.
        var setup = new MailSetupViewModel(services, _ => { }) { LooksUpAfter = TimeSpan.Zero, Watch = _ => { } };
        setup.StartNew();
        return (services, setup, asked);
    }

    private static byte[] Labels(string name) => [.. DnsMessage.Question(name, DnsType.MX).Skip(12).SkipLast(4)];

    // An answer as a resolver sends it: the question back, then one MX record for each host, pointing at the question's name.
    private static byte[] Reply(string name, string[] hosts)
    {
        var bytes = new List<byte>(DnsMessage.Question(name, DnsType.MX));
        bytes[2] = 0x81;
        bytes[3] = 0x80;
        bytes[7] = (byte)hosts.Length;
        foreach (var host in hosts)
        {
            byte[] data = [0, 10, .. Labels(host)];
            bytes.AddRange([0xC0, 0x0C, 0, (byte)DnsType.MX, 0, 1, 0, 0, 1, 44, (byte)(data.Length >> 8), (byte)data.Length]);
            bytes.AddRange(data);
        }
        return [.. bytes];
    }

    [Fact]
    public Task An_iCloud_address_picks_Apple_and_says_which_password_it_wants() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var (_, setup, asked) = Open(app);
        Assert.Equal("My own domain, or another service", setup.Provider.Label);
        Assert.False(setup.HasProviderHelp);

        setup.Address = "thandi@icloud.com";
        await setup.LookedUp;
        Assert.Equal("iCloud Mail (Apple)", setup.Provider.Label);
        Assert.Equal(("imap.mail.me.com", "993", "smtp.mail.me.com", "587"), (setup.ImapHost, setup.ImapPort, setup.SmtpHost, setup.SmtpPort));
        Assert.Equal(("App password", "The app password you made for Ignis"), (setup.PasswordLabel, setup.PasswordHint));
        Assert.StartsWith("Apple wants an app-specific password here", setup.ProviderHelp, StringComparison.Ordinal);
        Assert.True(setup.HasProviderLink);
        // A known address needs nothing looked up.
        Assert.Empty(asked);

        // Typed over with one on a host of her own, it goes back to the usual guess.
        setup.Address = "thandi@karoocoffee.co.za";
        await setup.LookedUp;
        Assert.Equal(MailProviderChoice.Other, setup.Provider);
        Assert.Equal(("mail.karoocoffee.co.za", "993", "smtp.karoocoffee.co.za", "465", "Password"), (setup.ImapHost, setup.ImapPort, setup.SmtpHost, setup.SmtpPort, setup.PasswordLabel));
        Assert.False(setup.HasProviderHelp);
    });

    [Fact]
    public Task An_own_domain_whose_mail_is_with_Google_is_found_by_looking_it_up() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var (_, setup, asked) = Open(app, new() { ["karoocoffee.co.za"] = ["aspmx.l.google.com", "alt1.aspmx.l.google.com"], ["fynbos.co.za"] = ["mail.fynbos.co.za"] });

        setup.Address = "thandi@karoocoffee.co.za";
        await setup.LookedUp;
        Assert.Equal(["karoocoffee.co.za"], asked);
        Assert.Equal("Gmail or Google Workspace", setup.Provider.Label);
        Assert.Equal("karoocoffee.co.za's mail is with Gmail or Google Workspace.", setup.ProviderNote);
        Assert.Equal(("imap.gmail.com", "smtp.gmail.com", "465"), (setup.ImapHost, setup.SmtpHost, setup.SmtpPort));
        Assert.Equal("App password", setup.PasswordLabel);

        // A domain on a host nobody knows stays on the guess, and so does one that can't be looked up.
        setup.Address = "lindiwe@fynbos.co.za";
        await setup.LookedUp;
        Assert.Equal((MailProviderChoice.Other, "mail.fynbos.co.za", ""), (setup.Provider, setup.ImapHost, setup.ProviderNote));
        setup.Address = "sam@offline.co.za";
        await setup.LookedUp;
        Assert.Equal((MailProviderChoice.Other, "mail.offline.co.za"), (setup.Provider, setup.ImapHost));
    });

    [Fact]
    public Task A_service_picked_by_hand_stays_whatever_the_address_says() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var (_, setup, asked) = Open(app, new() { ["karoocoffee.co.za"] = ["aspmx.l.google.com"] });

        // Picked before any address is typed, and picked away again: the servers come and go with it.
        setup.Provider = setup.Providers.First(p => p.Provider?.Id == "apple");
        Assert.Equal(("imap.mail.me.com", "587"), (setup.ImapHost, setup.SmtpPort));
        setup.Provider = MailProviderChoice.Other;
        Assert.Equal(("", "993", "", "465"), (setup.ImapHost, setup.ImapPort, setup.SmtpHost, setup.SmtpPort));

        setup.Provider = setup.Providers.First(p => p.Provider?.Id == "microsoft365");
        Assert.Equal(("outlook.office365.com", "smtp.office365.com", "587"), (setup.ImapHost, setup.SmtpHost, setup.SmtpPort));
        Assert.Contains("its own sign-in window", setup.ProviderHelp, StringComparison.Ordinal);

        setup.Address = "thandi@karoocoffee.co.za";
        await setup.LookedUp;
        Assert.Empty(asked);
        Assert.Equal("Microsoft 365 (work or school)", setup.Provider.Label);
        Assert.Equal("outlook.office365.com", setup.ImapHost);

        // Back to her own domain by hand: the guess from the address, and still no looking up behind her back.
        setup.Provider = MailProviderChoice.Other;
        Assert.Equal(("mail.karoocoffee.co.za", "smtp.karoocoffee.co.za", "465"), (setup.ImapHost, setup.SmtpHost, setup.SmtpPort));
        // A new mailbox starts from nothing picked.
        setup.StartNew();
        setup.Address = "thandi@gmail.com";
        Assert.Equal("Gmail or Google Workspace", setup.Provider.Label);
    });

    [Fact]
    public Task Saving_keeps_the_mailbox_as_it_signed_in_and_a_refusal_says_what_the_service_wants() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var (services, setup, _) = Open(app);
        var tried = new List<MailAccount>();
        setup.Check = (account, password) =>
        {
            tried.Add(account);
            return Task.FromResult(password == "abcd-efgh-ijkl-mnop"
                ? new MailChecked(account with { UserName = "thandi", SmtpUserName = account.Address })
                : new MailChecked(account, "The mail server didn't accept the password.", Refused: true));
        };
        setup.Address = "thandi@icloud.com";
        setup.DisplayName = "Thandi, Karoo Coffee";

        await setup.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Type the app password.", setup.Message);
        setup.Password = "her-apple-password";
        await setup.SaveCommand.ExecuteAsync(null);
        Assert.StartsWith("The mail server didn't accept the password. Apple wants an app-specific password here", setup.Message, StringComparison.Ordinal);
        Assert.True(setup.MessageIsProblem);
        Assert.False(setup.ShowServers);
        Assert.Empty(app.Store.ListMailAccounts());

        setup.Password = "abcd-efgh-ijkl-mnop";
        await setup.SaveCommand.ExecuteAsync(null);
        var kept = Assert.Single(app.Store.ListMailAccounts());
        Assert.Equal(("thandi@icloud.com", "imap.mail.me.com", "smtp.mail.me.com", 587, "thandi", "thandi@icloud.com"),
            (kept.Address, kept.ImapHost, kept.SmtpHost, kept.SmtpPort, kept.SignInName, kept.SmtpSignInName));
        Assert.Equal("abcd-efgh-ijkl-mnop", services.Secrets.Read(MailService.SecretName(kept)));

        // Opened again it shows Apple and both names, and saving it unchanged asks the server nothing.
        tried.Clear();
        setup.Edit(kept);
        Assert.Equal(("iCloud Mail (Apple)", "thandi", "thandi@icloud.com"), (setup.Provider.Label, setup.UserName, setup.SmtpUserName));
        await setup.SaveCommand.ExecuteAsync(null);
        Assert.Empty(tried);
        // Another sign-in name is checked with the server before it is kept.
        setup.Edit(kept);
        setup.UserName = "thandi.n";
        setup.Check = (account, _) =>
        {
            tried.Add(account);
            return Task.FromResult(new MailChecked(account));
        };
        await setup.SaveCommand.ExecuteAsync(null);
        Assert.Equal("thandi.n", Assert.Single(tried).UserName);
        Assert.Equal("thandi.n", app.Store.ListMailAccounts().Single().SignInName);
    });

    [Fact]
    public Task A_server_that_cant_be_reached_opens_the_server_settings() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var (services, setup, _) = Open(app);
        setup.Check = (account, _) => Task.FromResult(new MailChecked(account, "Couldn't reach the mail server. Check the internet connection and the server name."));
        setup.Address = "thandi@karoocoffee.co.za";
        setup.DisplayName = "Thandi";
        setup.Password = "karoo";
        await setup.SaveCommand.ExecuteAsync(null);
        Assert.True(setup.ShowServers);
        Assert.StartsWith("Couldn't reach the mail server.", setup.Message, StringComparison.Ordinal);
    });
}
