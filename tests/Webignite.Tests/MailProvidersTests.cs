using Webignite.Core.Mail;

namespace Webignite.Tests;

/// <summary>The mail services Ignis knows, and the check that tries what a person would otherwise have to find out.</summary>
public sealed class MailProvidersTests
{
    [Theory]
    [InlineData("thandi@icloud.com", "apple")]
    [InlineData("thandi@me.com", "apple")]
    [InlineData("Thandi@Gmail.com ", "google")]
    [InlineData("thandi@hotmail.co.za", "outlook")]
    [InlineData("thandi@outlook.com", "outlook")]
    [InlineData("thandi@live.co.za", "outlook")]
    [InlineData("thandi@yahoo.co.uk", "yahoo")]
    [InlineData("thandi@ymail.com", "yahoo")]
    [InlineData("thandi@fastmail.com", "fastmail")]
    [InlineData("thandi@mweb.co.za", "mweb")]
    [InlineData("thandi@karoocoffee.co.za", null)]
    [InlineData("thandi@liveable.co.za", null)]
    [InlineData("thandi", null)]
    public void An_address_says_which_mail_service_it_is_with(string address, string? id) =>
        Assert.Equal(id, MailProviders.ForAddress(address)?.Id);

    [Fact]
    public void Who_takes_in_an_own_domains_mail_says_where_it_is_hosted()
    {
        Assert.Equal("google", MailProviders.ForMailExchangers(["1 aspmx.l.google.com.", "5 alt1.aspmx.l.google.com."])?.Id);
        Assert.Equal("google", MailProviders.ForMailExchangers(["1 SMTP.GOOGLE.COM"])?.Id);
        Assert.Equal("microsoft365", MailProviders.ForMailExchangers(["0 karoocoffee-co-za.mail.protection.outlook.com."])?.Id);
        Assert.Equal("apple", MailProviders.ForMailExchangers(["10 mx01.mail.icloud.com.", "10 mx02.mail.icloud.com."])?.Id);
        Assert.Equal("zoho-paid", MailProviders.ForMailExchangers(["10 mx.zoho.com.", "20 mx2.zoho.com."])?.Id);
        Assert.Equal("fastmail", MailProviders.ForMailExchangers(["10 in1-smtp.messagingengine.com."])?.Id);
        // A host of its own, a filter in front of the real one, a look-alike name, or nothing at all: nobody known.
        Assert.Null(MailProviders.ForMailExchangers(["10 mail.karoocoffee.co.za."]));
        Assert.Null(MailProviders.ForMailExchangers(["10 mx.notgoogle.com."]));
        Assert.Null(MailProviders.ForMailExchangers([]));
    }

    [Fact]
    public void A_known_service_fills_in_its_own_servers_and_ports()
    {
        var apple = MailAccounts.Suggest("thandi@icloud.com", "Thandi");
        Assert.Equal(("imap.mail.me.com", 993, "smtp.mail.me.com", 587), (apple.ImapHost, apple.ImapPort, apple.SmtpHost, apple.SmtpPort));
        var gmail = MailAccounts.Suggest("thandi@gmail.com", "Thandi");
        Assert.Equal(("imap.gmail.com", 993, "smtp.gmail.com", 465), (gmail.ImapHost, gmail.ImapPort, gmail.SmtpHost, gmail.SmtpPort));
        // An own domain on Google Workspace, once that is picked or found out.
        var workspace = MailAccounts.Suggest("thandi@karoocoffee.co.za", "Thandi", MailProviders.Find("google"));
        Assert.Equal(("thandi@karoocoffee.co.za", "imap.gmail.com", "smtp.gmail.com"), (workspace.Address, workspace.ImapHost, workspace.SmtpHost));
        Assert.Equal("google", MailProviders.ForServers(workspace.ImapHost, workspace.SmtpHost)?.Id);
        Assert.Equal("microsoft365", MailProviders.ForServers("outlook.office365.com", "smtp.office365.com")?.Id);
        Assert.Equal("outlook", MailProviders.ForServers("outlook.office365.com", "smtp-mail.outlook.com")?.Id);
        Assert.Null(MailProviders.ForServers("mail.karoocoffee.co.za", "smtp.karoocoffee.co.za"));
    }

    [Fact]
    public void Every_service_has_what_adding_a_mailbox_needs()
    {
        Assert.Equal(MailProviders.All.Count, MailProviders.All.Select(p => p.Id).Distinct().Count());
        foreach (var provider in MailProviders.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(provider.Name));
            Assert.True(provider.ImapPort == 993 && provider.SmtpPort is 465 or 587, provider.Id);
            Assert.True(provider.SignIn == MailSignIn.Password || provider.Help.Length > 0, provider.Id + " says what to type");
            Assert.Equal(provider.HelpLink is null, provider.HelpLinkText is null);
            Assert.DoesNotContain('\u2014', provider.Name + provider.Help + provider.OwnDomainHelp);
            // No two services claim the same address.
            Assert.All(provider.Domains, d => Assert.Equal(provider.Id, MailProviders.ForAddress("x@" + d)?.Id));
        }
        Assert.Equal("App password", MailProviders.PasswordLabel(MailProviders.Find("apple")));
        Assert.Equal("Password", MailProviders.PasswordLabel(MailProviders.Find("mweb")));
        Assert.Equal("Password", MailProviders.PasswordLabel(null));
    }

    [Fact]
    public void An_own_domain_on_iCloud_is_told_to_sign_in_with_the_iCloud_address()
    {
        var apple = MailProviders.Find("apple");
        Assert.DoesNotContain("@icloud.com address", MailProviders.HelpFor(apple, "thandi@icloud.com"), StringComparison.Ordinal);
        Assert.EndsWith("type your @icloud.com address as the sign-in name.", MailProviders.HelpFor(apple, "thandi@karoocoffee.co.za"), StringComparison.Ordinal);
        Assert.Equal("", MailProviders.HelpFor(null, "thandi@karoocoffee.co.za"));
    }

    private static MailAccount Box(string address, string imap, string smtp, int smtpPort = 465) => new()
    {
        Id = "a", DisplayName = "Thandi", Address = address, ImapHost = imap, SmtpHost = smtp, SmtpPort = smtpPort,
    };

    // A pretend pair of servers: which names each lets in, and which servers are there at all.
    private static (Func<MailServer, string, Task<MailTry>> Try, List<string> Tried) Servers(Func<MailServer, string, MailTryResult> answer)
    {
        var tried = new List<string>();
        return ((server, name) =>
        {
            tried.Add($"{server.Host}:{server.Port} {name}");
            var result = answer(server, name);
            return Task.FromResult(new MailTry(result, result switch
            {
                MailTryResult.Refused => "The mail server didn't accept the password.",
                MailTryResult.Failed => "Couldn't reach the mail server. Check the internet connection and the server name.",
                _ => null,
            }));
        }, tried);
    }

    [Fact]
    public async Task Apple_is_signed_in_to_with_the_name_before_the_at_and_sends_with_the_whole_address()
    {
        var (imap, imapTried) = Servers((_, name) => name == "thandi" ? MailTryResult.Worked : MailTryResult.Refused);
        var (smtp, smtpTried) = Servers((_, name) => name == "thandi@icloud.com" ? MailTryResult.Worked : MailTryResult.Refused);
        var check = await MailSetupCheck.RunAsync(MailAccounts.Suggest("thandi@icloud.com", "Thandi"), imap, smtp);

        Assert.Null(check.Problem);
        Assert.Equal(("thandi", "thandi@icloud.com"), (check.Account.SignInName, check.Account.SmtpSignInName));
        Assert.Equal(["imap.mail.me.com:993 thandi"], imapTried);
        Assert.Equal(["smtp.mail.me.com:587 thandi@icloud.com"], smtpTried);
    }

    [Fact]
    public async Task An_Apple_account_that_wants_the_whole_address_gets_in_on_the_second_try()
    {
        var (imap, imapTried) = Servers((_, name) => name.Contains('@') ? MailTryResult.Worked : MailTryResult.Refused);
        var (smtp, _) = Servers((_, name) => name.Contains('@') ? MailTryResult.Worked : MailTryResult.Refused);
        var check = await MailSetupCheck.RunAsync(MailAccounts.Suggest("thandi@me.com", "Thandi"), imap, smtp);

        Assert.Null(check.Problem);
        Assert.Equal(["imap.mail.me.com:993 thandi", "imap.mail.me.com:993 thandi@me.com"], imapTried);
        // Nothing differs from the address, so nothing is stored about it.
        Assert.Equal((null, null), (check.Account.UserName, check.Account.SmtpUserName));
    }

    [Fact]
    public async Task A_wrong_password_is_tried_twice_at_most_and_the_note_says_what_the_service_wants()
    {
        var (imap, imapTried) = Servers((_, _) => MailTryResult.Refused);
        var (smtp, smtpTried) = Servers((_, _) => MailTryResult.Worked);
        var apple = await MailSetupCheck.RunAsync(MailAccounts.Suggest("thandi@icloud.com", "Thandi"), imap, smtp);
        Assert.True(apple.Refused);
        Assert.Equal(2, imapTried.Count);
        Assert.Empty(smtpTried);
        Assert.StartsWith("The mail server didn't accept the password. Apple wants an app-specific password here", MailSetupCheck.Said(apple), StringComparison.Ordinal);

        // Microsoft has no password that works: the note says so rather than leaving the person to try others.
        var outlook = await MailSetupCheck.RunAsync(MailAccounts.Suggest("thandi@hotmail.com", "Thandi"), imap, smtp);
        Assert.Contains("Microsoft only lets a mail program in through its own sign-in window", MailSetupCheck.Said(outlook, ownSignIn: false), StringComparison.Ordinal);
        // With Microsoft's sign-in in Ignis, it says where that is.
        Assert.EndsWith(MailProviders.MicrosoftTypedPassword, MailSetupCheck.Said(outlook, ownSignIn: true), StringComparison.Ordinal);
        Assert.Equal(MailSetupCheck.Said(apple, ownSignIn: false), MailSetupCheck.Said(apple, ownSignIn: true));

        // A host of one's own has nothing more to say, and the one name is tried once.
        imapTried.Clear();
        var own = await MailSetupCheck.RunAsync(MailAccounts.Suggest("thandi@karoocoffee.co.za", "Thandi"), imap, smtp);
        Assert.Equal("The mail server didn't accept the password.", MailSetupCheck.Said(own));
        Assert.Equal(["mail.karoocoffee.co.za:993 thandi@karoocoffee.co.za"], imapTried);
        Assert.Null(MailSetupCheck.Said(new MailChecked(own.Account)));
    }

    [Fact]
    public async Task Guessed_servers_that_arent_there_give_way_to_the_other_usual_names_and_port()
    {
        // A host that has only mail.domain, and takes outgoing mail on 587.
        var (imap, imapTried) = Servers((server, _) => server.Host == "mail.karoocoffee.co.za" ? MailTryResult.Worked : MailTryResult.Failed);
        var (smtp, smtpTried) = Servers((server, _) => server is { Host: "mail.karoocoffee.co.za", Port: 587 } ? MailTryResult.Worked : MailTryResult.Failed);
        var check = await MailSetupCheck.RunAsync(MailAccounts.Suggest("thandi@karoocoffee.co.za", "Thandi"), imap, smtp);

        Assert.Null(check.Problem);
        Assert.Equal(("mail.karoocoffee.co.za", 993, "mail.karoocoffee.co.za", 587), (check.Account.ImapHost, check.Account.ImapPort, check.Account.SmtpHost, check.Account.SmtpPort));
        Assert.Single(imapTried);
        Assert.Equal(["smtp.karoocoffee.co.za:465", "smtp.karoocoffee.co.za:587", "mail.karoocoffee.co.za:465", "mail.karoocoffee.co.za:587"], smtpTried.Select(t => t.Split(' ')[0]));

        // imap.domain where mail.domain has nothing.
        var (other, _) = Servers((server, _) => server.Host == "imap.karoocoffee.co.za" ? MailTryResult.Worked : MailTryResult.Failed);
        var (sends, _) = Servers((_, _) => MailTryResult.Worked);
        Assert.Equal("imap.karoocoffee.co.za", (await MailSetupCheck.RunAsync(MailAccounts.Suggest("thandi@karoocoffee.co.za", "Thandi"), other, sends)).Account.ImapHost);

        // Nothing there at all: the problem of the servers as they were typed, and the mailbox as it was.
        var (nothing, _) = Servers((_, _) => MailTryResult.Failed);
        var none = await MailSetupCheck.RunAsync(MailAccounts.Suggest("thandi@karoocoffee.co.za", "Thandi"), nothing, nothing);
        Assert.False(none.Refused);
        Assert.StartsWith("Couldn't reach the mail server.", none.Problem, StringComparison.Ordinal);
        Assert.Equal("mail.karoocoffee.co.za", none.Account.ImapHost);
    }

    [Fact]
    public async Task Servers_and_names_the_person_typed_are_the_only_ones_tried()
    {
        var (imap, imapTried) = Servers((_, _) => MailTryResult.Failed);
        var typed = Box("thandi@karoocoffee.co.za", "mx7.hostco.example", "mx7.hostco.example", 587);
        await MailSetupCheck.RunAsync(typed, imap, imap);
        Assert.Equal(["mx7.hostco.example:993 thandi@karoocoffee.co.za"], imapTried);

        // A known service's servers are never swapped for guesses either.
        Assert.Single(MailSetupCheck.ImapServers(MailAccounts.Suggest("thandi@gmail.com", "Thandi")));
        Assert.Single(MailSetupCheck.SmtpServers(MailAccounts.Suggest("thandi@karoocoffee.co.za", "Thandi", MailProviders.Find("google"))));

        // An own domain on iCloud signs in with the iCloud address she typed, for both.
        var (ok, okTried) = Servers((_, _) => MailTryResult.Worked);
        var own = MailAccounts.Suggest("thandi@karoocoffee.co.za", "Thandi", MailProviders.Find("apple")) with { UserName = "thandi.n@icloud.com" };
        var check = await MailSetupCheck.RunAsync(own, ok, ok);
        Assert.Equal(["imap.mail.me.com:993 thandi.n@icloud.com", "smtp.mail.me.com:587 thandi@karoocoffee.co.za"], okTried);
        Assert.Equal(("thandi.n@icloud.com", "thandi@karoocoffee.co.za"), (check.Account.SignInName, check.Account.SmtpSignInName));
        var both = await MailSetupCheck.RunAsync(own with { SmtpUserName = "thandi.n@icloud.com" }, ok, ok);
        Assert.Equal("thandi.n@icloud.com", both.Account.SmtpSignInName);
    }

    [Fact]
    public void The_sign_in_name_for_sending_goes_to_the_phone_with_the_mailbox()
    {
        var account = MailAccounts.Suggest("thandi@icloud.com", "Thandi") with { UserName = "thandi", SmtpUserName = "thandi@icloud.com" };
        var now = new DateTimeOffset(2026, 12, 29, 9, 0, 0, TimeSpan.Zero);
        var code = MailboxTransfer.Make(account, "abcd-efgh", now);
        var (scanned, problem) = MailboxTransfer.Open(code.Payload, code.Code, now, () => "p1");
        Assert.Null(problem);
        Assert.Equal(("thandi", "thandi@icloud.com", 587), (scanned!.Account.SignInName, scanned.Account.SmtpSignInName, scanned.Account.SmtpPort));

        var key = new byte[32];
        var fromPc = MyMailboxes.Open(MyMailboxes.Make("me", [(account, "abcd-efgh")], key), key)!;
        Assert.Equal("thandi@icloud.com", MyMailboxes.ToAccount(fromPc[0], "p2", now).SmtpSignInName);
        // A phone that had it from before the name was kept takes the name on.
        var changes = MyMailboxes.Plan([account with { SmtpUserName = null }], _ => "abcd-efgh", fromPc, [account.Address]);
        Assert.Equal("thandi@icloud.com", Assert.Single(changes.Change).Account.SmtpUserName);
    }
}
