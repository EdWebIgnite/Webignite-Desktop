using System.Security.Cryptography;
using Webignite.Core.Alerts;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Core.Writing;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Tests;

/// <summary>The rules behind the second pass over Mail in docs/bug-review.md; each test names its finding.</summary>
public sealed class MailSecondPassTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-mail-second").FullName;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private LocalStore Store() => new(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));

    private static MailSummary Mail(uint uid, string box = "INBOX", string? id = null, string subject = "Site") => new()
    {
        AccountId = "a", Folder = box, Uid = uid, From = new MailPerson(null, "thandi@karoo.co.za"), To = [new MailPerson(null, "eddie@webignite.co.za")],
        Subject = subject, MessageId = id ?? $"m{uid}@x", Date = Now,
    };

    private static MailFolder Folder(string path, FolderRole role = FolderRole.Other, string? separator = null) => new()
    {
        AccountId = "a", Path = path, Name = path[(path.LastIndexOfAny(['.', '/']) + 1)..], Role = role, Separator = separator,
    };

    private static (MailService Mail, MailAccount Account) Open(LocalStore store, FakeImapServer imap)
    {
        var account = new MailAccount
        {
            Id = "a", DisplayName = "Eddie", Address = "eddie@webignite.co.za", ImapHost = "127.0.0.1", ImapPort = imap.Port, SmtpHost = "127.0.0.1", SmtpPort = 1,
        };
        store.SaveMailAccount(account);
        var secrets = new MemorySecretStore();
        secrets.Write(MailService.SecretName(account), "karoo");
        return (new MailService(store, secrets), account);
    }

    private static string Invite(int sequence, string day, string start = "090000", string end = "100000", string place = "Office") =>
        "BEGIN:VCALENDAR\r\nMETHOD:REQUEST\r\nBEGIN:VEVENT\r\nUID:site@bosveld\r\nDTSTAMP:20261101T080000Z\r\nSEQUENCE:" + sequence
        + $"\r\nSUMMARY:Site\r\nLOCATION:{place}\r\nDTSTART:{day}T{start}\r\nDTEND:{day}T{end}\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

    private static MeetingInvite Read(string calendar) => MeetingInvites.InMail("Site", "", null, calendar, new DateOnly(2026, 11, 1), TimeZoneInfo.Utc)!;

    [Fact] // M31, M45
    public void Only_a_later_invite_says_a_meeting_changed()
    {
        var entry = new CalendarEvent
        {
            Id = "e", Title = "Site", Date = new DateOnly(2026, 11, 26), Start = new TimeOnly(9, 0), End = new TimeOnly(10, 0), Location = "Office",
            InviteId = "site@bosveld", MailId = "second", InviteSequence = 1, InviteStamp = new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero),
        };
        Assert.Equal(InviteChange.None, Read(Invite(0, "20261125")).ChangeFrom(entry, "first"));
        Assert.Equal(InviteChange.None, Read(Invite(1, "20261126")).ChangeFrom(entry, "second"));
        Assert.Equal(InviteChange.When, Read(Invite(2, "20261127")).ChangeFrom(entry, "third"));
        Assert.Equal(InviteChange.End, Read(Invite(2, "20261126", end: "110000")).ChangeFrom(entry, "third"));
        Assert.Equal(InviteChange.Place, Read(Invite(2, "20261126", place: "Their shop")).ChangeFrom(entry, "third"));
    }

    [Fact] // M32
    public void Outlooks_display_name_isnt_an_address_and_Googles_present_file_keeps_the_rest()
    {
        const string outlook = "First Name,Last Name,Company,E-mail Address,E-mail Type,E-mail Display Name\r\nPieter,van Wyk,Bosveld,pieter@bosveld.co.za,SMTP,Pieter van Wyk (pieter@bosveld.co.za)\r\n";
        Assert.Equal(["pieter@bosveld.co.za"], Assert.Single(ContactFiles.FromCsv(outlook, Now)).Emails.Select(e => e.Value));

        const string google = "First Name,Last Name,Organization Name,Organization Title,Labels,E-mail 1 - Label,E-mail 1 - Value,Phone 1 - Label,Phone 1 - Value\r\n"
            + "Lerato,Dlamini,Fynbos Physio,Owner,* myContacts ::: Newsletter,Work,lerato@fynbos.co.za,Mobile,021 555 0199\r\n";
        var lerato = Assert.Single(ContactFiles.FromCsv(google, Now));
        Assert.Equal(("Fynbos Physio", "Owner"), (lerato.Company, lerato.Role));
        Assert.Equal(["Newsletter"], lerato.Groups);
        Assert.Equal(["021 555 0199"], lerato.Phones.Select(p => p.Value));
    }

    [Fact] // M67
    public void Birthdays_and_the_assistant_go_along_in_contacts_files()
    {
        var person = new Person
        {
            Id = "p", Name = "Thandi", Emails = [new("Work", "t@karoo.co.za")], Notes = "- likes mornings", Birthday = new Birthday(5, 3),
            Assistant = new PersonAssistant("Sipho", "sipho@karoo.co.za", null),
        };
        foreach (var back in new[] { ContactFiles.FromCsv(ContactFiles.ToCsv([person], _ => null), Now), ContactFiles.FromVCard(ContactFiles.ToVCard([person], _ => null), Now) })
        {
            var one = Assert.Single(back);
            Assert.Equal(("- likes mornings", new Birthday(5, 3), "Sipho"), (one.Notes, one.Birthday, one.Assistant?.Name));
        }
    }

    [Fact] // M33
    public void Each_picture_in_a_mail_is_its_own()
    {
        var html = new MimeKit.TextPart("html") { Text = "<img src=\"cid:image1\"><img src=\"cid:image10\"><img src=\"cid:logo%40karoo\">" };
        MimeKit.MimePart Picture(string id, byte data) => new("image", "png") { ContentId = id, Content = new MimeKit.MimeContent(new MemoryStream([data])), ContentTransferEncoding = MimeKit.ContentEncoding.Base64 };
        var message = new MimeKit.MimeMessage { Body = new MimeKit.Multipart("related") { html, Picture("image1", 1), Picture("image10", 2), Picture("logo@karoo", 3) } };
        var shown = MailReader.Read(MailComposer.ToBytes(message), allowRemoteImages: false).Html!;
        Assert.Equal(["AQ==", "Ag==", "Aw=="], System.Text.RegularExpressions.Regex.Matches(shown, "base64,([^\"]+)").Select(m => m.Groups[1].Value));
    }

    [Fact] // M34
    public void A_clients_own_Archive_folder_isnt_the_mailboxes()
    {
        var roles = MailFolders.Roles([("INBOX", '.', null), ("INBOX.Sent", '.', null), ("INBOX.Karoo", '.', null), ("INBOX.Karoo.Archive", '.', null)]);
        Assert.Equal((FolderRole.Sent, FolderRole.Other), (roles["INBOX.Sent"], roles["INBOX.Karoo.Archive"]));
        // Named by the server: another folder with such a name is the person's own.
        var said = MailFolders.Roles([("INBOX", '/', null), ("[Gmail]/Sent Mail", '/', FolderRole.Sent), ("Sent", '/', null)]);
        Assert.Equal((FolderRole.Sent, FolderRole.Other), (said["[Gmail]/Sent Mail"], said["Sent"]));
        Assert.NotNull(FolderNames.CheckOwn("Archive", "INBOX", "."));
        Assert.Null(FolderNames.CheckOwn("Archive 2025", "INBOX", "."));
    }

    [Fact] // M64
    public void A_dot_in_a_name_is_part_of_it_where_folders_are_parted_by_a_slash()
    {
        Assert.Equal("", FolderNames.Parent("webignite.co.za", "/"));
        Assert.Equal("Clients", FolderNames.Parent("Clients/webignite.co.za", "/"));
        Assert.Equal("Clients/karoo.co.za", FolderNames.Renamed("Clients/webignite.co.za", "karoo.co.za", "/"));
        Assert.False(FolderNames.IsAtOrInside("webignite.co.za", "webignite", "/"));
        Assert.True(FolderNames.IsAtOrInside("INBOX.Karoo.Old", "INBOX.Karoo", "."));
    }

    [Fact] // M36
    public void A_numbered_list_goes_on_after_an_indented_point()
    {
        var document = new RichDocument();
        TextBlock Point(string text, int indent = 0) => new(text) { List = ListKind.Number, Indent = indent };
        document.Blocks.AddRange([Point("Design"), Point("Logo", 1), Point("Build")]);
        Assert.Contains("start=\"2\"", RichHtml.Write(document, RichHtml.ToDataAddress), StringComparison.Ordinal);
        Assert.Contains("2. Build", RichText.ToText(document), StringComparison.Ordinal);
        Assert.Contains("2. Build", RichText.ToText(RichHtml.Read(RichHtml.Write(document, RichHtml.ToDataAddress))), StringComparison.Ordinal);
    }

    [Fact] // M60
    public void Double_spaces_and_what_is_in_a_table_stay()
    {
        var document = new RichDocument();
        document.Blocks.Add(new TextBlock("Total:   R 500  ex VAT"));
        var back = Assert.IsType<TextBlock>(Assert.Single(RichHtml.Read(RichHtml.Write(document, RichHtml.ToDataAddress)).Blocks));
        Assert.Equal("Total:   R 500  ex VAT", back.Text.Replace('\u00A0', ' '));

        var table = RichHtml.Read("<table><tr><td><ol><li>Design</li><li>Build</li></ol></td><td>&nbsp;</td></tr></table>").Blocks.OfType<TableBlock>().Single();
        Assert.Equal(("1. Design\n2. Build", ""), (table.Rows[0][0].Text, table.Rows[0][1].Text));

        const string dot = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
        var logo = RichHtml.Read($"<table><tr><td><img src=\"data:image/png;base64,{dot}\">Karoo</td></tr></table>");
        Assert.Single(logo.Blocks.OfType<PictureBlock>());
        Assert.Equal("Karoo", logo.Blocks.OfType<TableBlock>().Single().Rows[0][0].Text);
    }

    [Fact] // M59
    public void Words_inside_a_form_show_and_the_form_doesnt()
    {
        var shown = MailHtml.Sanitise("<form action=\"https://x\"><p>Your order is on its way</p><input name=\"card\"><button>Pay</button><select><option>One</option></select></form>", allowRemoteImages: false);
        Assert.Contains("Your order is on its way", shown, StringComparison.Ordinal);
        foreach (var part in new[] { "<form", "<input", "<button", "<select", "One" })
            Assert.DoesNotContain(part, shown, StringComparison.OrdinalIgnoreCase);
    }

    [Fact] // M58
    public void An_address_in_a_mail_is_read_as_a_new_mail()
    {
        var link = MailtoLink.Parse("mailto:thandi@karoo.co.za,sipho@karoo.co.za?subject=Site%20launch&amp;body=Hi%0D%0AThere&cc=pieter@bosveld.co.za&bcc=x@y.co.za&attach=c:\\secret")!;
        Assert.Equal(["thandi@karoo.co.za", "sipho@karoo.co.za"], link.To.Select(p => p.Address));
        Assert.Equal(("Site launch", "Hi\nThere", "pieter@bosveld.co.za"), (link.Subject, link.Body, Assert.Single(link.Cc).Address));
        Assert.Null(MailtoLink.Parse("https://karoo.co.za"));
        Assert.Null(MailtoLink.Parse("mailto:"));
        Assert.Equal("a%zz", MailtoLink.Parse("mailto:a@b.co.za?subject=a%zz")!.Subject);
    }

    [Fact] // M57
    public void Pictures_in_the_words_count_and_programs_are_the_same_everywhere()
    {
        var mail = new OutgoingMail { AccountId = "a", To = [new(null, "a@b.co.za")], Images = [new InlineImage("logo", new byte[OutgoingRules.MaxAttachmentBytes + 1], "image/png")] };
        Assert.Contains("pictures", Assert.Single(OutgoingRules.CheckForSending(mail, [])), StringComparison.Ordinal);
        Assert.Equal(OutgoingRules.MaxAttachmentBytes, AssistantFiles.MostPerMail);
        foreach (var name in new[] { "setup.exe", "run.ps1", "Bosveld.command", "driver.sys", "quote.pdf.scr " })
            Assert.True(AttachmentPreview.IsProgram(name), name);
    }

    [Fact] // M62
    public void A_groups_keyword_is_plain_letters()
    {
        Assert.Equal("own-kliente-se-navrae", Triage.OwnKeyword("Kliënte se navrae"));
        Assert.All(Triage.OwnKeyword("Клиенты"), c => Assert.True(char.IsAscii(c)));
        Assert.NotEqual(Triage.OwnKeyword("Клиенты"), Triage.OwnKeyword("Счета"));
        Assert.Equal("", Triage.OwnKeyword(" !? "));
    }

    [Fact] // M61, M72
    public void Only_a_mails_own_words_count()
    {
        const string text = "Thanks\nI'll send it on Monday.\n\nKind regards,\nEddie\n\nOn 3 November 2026 Thandi wrote:\nCan you send the logo?";
        Assert.DoesNotContain("logo", ThreadSummaries.WithoutQuoted(text), StringComparison.Ordinal);
        Assert.Contains("I'll send it on Monday.", ThreadSummaries.Fresh(text), StringComparison.Ordinal);
        Assert.DoesNotContain("Eddie", ThreadSummaries.Fresh(text), StringComparison.Ordinal);

        var asked = Mail(1, "Sent", subject: "The newsletter") with { From = new(null, "eddie@webignite.co.za"), To = [new(null, "thandi@karoo.co.za")], Date = Now.AddDays(-5) };
        Assert.Single(Unanswered.Find([asked], [], ["eddie@webignite.co.za"], new WaitingSettings(), Now, text: _ => "Can you check the newsletter?"));
        Assert.Empty(Unanswered.Find([asked], [], ["eddie@webignite.co.za"], new WaitingSettings(), Now, text: _ => "Can you see this? Unsubscribe here"));
    }

    [Fact] // M72
    public void Two_folders_with_one_name_are_told_apart()
    {
        MailFolder[] folders = [Folder("INBOX", FolderRole.Inbox, "."), Folder("INBOX.Karoo", separator: "."), Folder("INBOX.Karoo.Old", separator: "."), Folder("INBOX.Bosveld", separator: "."), Folder("INBOX.Bosveld.Old", separator: ".")];
        Assert.Equal("Old (in Karoo)", FolderLabels.Of("INBOX.Karoo.Old", folders));
        Assert.Equal("Old (in Bosveld)", FolderLabels.Of("INBOX.Bosveld.Old", folders));
        Assert.Equal("Karoo", FolderLabels.Of("INBOX.Karoo", folders));
    }

    [Fact] // M47
    public void Mail_snoozed_again_still_goes_back_to_where_it_came_from()
    {
        MailFolder[] folders = [Folder("INBOX", FolderRole.Inbox, "."), Folder("INBOX.Snoozed", separator: "."), Folder("INBOX.Karoo", separator: ".")];
        var before = new SnoozedMail { AccountId = "a", MessageId = "m1@x", BackTo = "INBOX.Karoo", Until = Now };
        Assert.Equal("INBOX.Karoo", Snooze.ComesFrom(Mail(1, "INBOX.Snoozed"), [before], folders));
        Assert.Equal("INBOX", Snooze.ComesFrom(Mail(2, "INBOX.Snoozed"), [before], folders));
        Assert.Equal("INBOX.Karoo", Snooze.ComesFrom(Mail(3, "INBOX.Karoo"), [before], folders));
        Assert.Equal(Now.AddDays(1), Assert.Single(Snooze.With([before], [before with { Until = Now.AddDays(1) }])).Until);
    }

    [Fact] // M54
    public void A_rule_stops_giving_a_category_that_is_gone()
    {
        MailRule Rule(string id, string? moves) => new() { Id = id, AccountId = "a", Match = RuleMatch.Sender, Text = "x", Category = "Accounts", MoveTo = moves };
        var left = Assert.Single(MailRules.CategoryRemoved([Rule("only", null), Rule("moves", "Banking")], "accounts"));
        Assert.Equal(("moves", null), (left.Id, left.Category));
    }

    [Fact] // M70
    public void Known_mail_services_get_their_real_servers()
    {
        var gmail = MailAccounts.Suggest("eddie@gmail.com", "Eddie");
        Assert.Equal(("imap.gmail.com", "smtp.gmail.com"), (gmail.ImapHost, gmail.SmtpHost));
        Assert.Equal("mail.webignite.co.za", MailAccounts.Suggest("eddie@webignite.co.za", "Eddie").ImapHost);
    }

    [Fact] // M71
    public void A_second_sweep_keeps_the_first_ones_undo()
    {
        SortedMail Sorted(uint uid) => new("a", "INBOX", uid, "own-hosting");
        var today = new DateOnly(2026, 11, 20);
        var first = new MorningResult { Day = today, Sorted = true, SortedMail = [Sorted(1), Sorted(2)] };
        var second = new MorningResult { Day = today, Sorted = true, SortedMail = [Sorted(3)] }.After(first);
        Assert.Equal([1u, 2u, 3u], second.SortedMail.Select(m => m.Uid));
        Assert.Equal(3, Assert.Single(second.Groups).Count);
        Assert.Single(new MorningResult { Day = today, SortedMail = [Sorted(3)] }.After(first with { SortUndone = true }).SortedMail);
        Assert.Single(new MorningResult { Day = today.AddDays(1), SortedMail = [Sorted(3)] }.After(first).SortedMail);
    }

    [Fact] // M51
    public async Task A_refused_password_isnt_tried_at_every_check()
    {
        using var store = Store();
        await using var imap = new FakeImapServer("INBOX") { RefusesPassword = true };
        var (mail, account) = Open(store, imap);
        await using (mail)
        {
            var now = Now;
            mail.Now = () => now;
            await Assert.ThrowsAsync<MailException>(() => mail.SyncAccountAsync(account, Cancel));
            var asked = imap.SignIns.Count;
            Assert.True(asked > 0);
            Assert.Contains("tries again at", (await Assert.ThrowsAsync<MailException>(() => mail.SyncAccountAsync(account, Cancel))).Message, StringComparison.Ordinal);
            Assert.Equal(asked, imap.SignIns.Count);
            now += RefusedSignIn.WaitAfter(1);
            await Assert.ThrowsAsync<MailException>(() => mail.SyncAccountAsync(account, Cancel));
            Assert.True(imap.SignIns.Count > asked);
            // The password typed again is tried at once.
            imap.RefusesPassword = false;
            mail.SavePassword(account, "right");
            await mail.SyncAccountAsync(account, Cancel);
            Assert.Null(mail.WaitsForPassword(account));
        }
        Assert.Equal(TimeSpan.FromHours(4), RefusedSignIn.WaitAfter(50));
    }

    [Fact] // M51
    public async Task A_no_to_the_name_for_sending_leaves_incoming_mail_alone()
    {
        using var store = Store();
        await using var imap = new FakeImapServer("INBOX");
        await using var smtp = new FakeSmtpServer { LetsIn = _ => false };
        var (mail, account) = Open(store, imap);
        await using (mail)
        {
            var note = new OutgoingMail { AccountId = "a", To = [new MailPerson(null, "thandi@karoo.co.za")], Subject = "Site", Body = "Done" };
            var own = account with { SmtpPort = smtp.Port, SmtpUserName = "wrong" };
            await Assert.ThrowsAsync<MailException>(() => mail.SendAsync(own, MailComposer.Build(note, own), cancel: Cancel));
            Assert.Null(mail.WaitsForPassword(own));
            // The same name for both: the password itself was turned down.
            var same = own with { SmtpUserName = null };
            await Assert.ThrowsAsync<MailException>(() => mail.SendAsync(same, MailComposer.Build(note, same), cancel: Cancel));
            Assert.NotNull(mail.WaitsForPassword(same));
        }
    }

    [Fact] // M65
    public async Task A_move_that_stopped_part_way_says_what_did_move()
    {
        using var store = Store();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Karoo", "INBOX.Done") { StuckFolder = "INBOX.Karoo" };
        var (mail, account) = Open(store, imap);
        await using (mail)
        {
            MailSummary[] both = [Mail(imap.Add("INBOX", "m1@x"), id: "m1@x"), Mail(imap.Add("INBOX.Karoo", "m2@x"), "INBOX.Karoo", "m2@x")];
            store.SaveMailSummaries(both);
            var partly = await Assert.ThrowsAsync<MailPartlyMovedException>(() => mail.MoveAsync(account, both, "INBOX.Done", Cancel));
            Assert.Equal("m1@x", Assert.Single(partly.Gone).MessageId);
            Assert.Equal("INBOX.Done", Assert.Single(partly.Moved).Now.Folder);
            Assert.StartsWith("Only 1 of 2 moved.", partly.Message, StringComparison.Ordinal);
            Assert.Empty(store.ListMailSummaries("a", "INBOX"));
            Assert.Single(store.ListMailSummaries("a", "INBOX.Karoo"));
        }
    }

    [Fact] // M66
    public async Task Nothing_is_changed_in_a_folder_numbered_afresh()
    {
        using var store = Store();
        await using var imap = new FakeImapServer("INBOX", "INBOX.Done");
        var (mail, account) = Open(store, imap);
        await using (mail)
        {
            imap.Add("INBOX", "m1@x");
            await mail.SyncFolderAsync(account, "INBOX", cancel: Cancel);
            var kept = Assert.Single(store.ListMailSummaries("a", "INBOX"));
            imap.Numbering = 2;
            Assert.Contains("afresh", (await Assert.ThrowsAsync<MailException>(() => mail.MoveAsync(account, [kept], "INBOX.Done", Cancel))).Message, StringComparison.Ordinal);
            await Assert.ThrowsAsync<MailException>(() => mail.MarkAsync(account, [kept], MailMark.Important, true, Cancel));
            Assert.Equal(["m1@x"], imap.MessageIds("INBOX"));
            Assert.Empty(imap.Marked);
        }
    }

    [Fact] // M63
    public async Task Mark_all_read_reaches_mail_not_kept_here()
    {
        using var store = Store();
        await using var imap = new FakeImapServer("INBOX");
        var (mail, account) = Open(store, imap);
        await using (mail)
        {
            var (old, kept) = (imap.Add("INBOX", "old@x"), imap.Add("INBOX", "kept@x"));
            imap.Unread.UnionWith([old, kept]);
            store.SaveMailFolder(Folder("INBOX", FolderRole.Inbox) with { Unread = 2 });
            store.SaveMailSummaries([Mail(kept, id: "kept@x")]);
            Assert.True(Assert.Single(await mail.MarkAllReadAsync(account, "INBOX", Cancel)).Seen);
            Assert.Empty(imap.Unread);
            Assert.Equal(0, store.ListMailFolders("a").Single().Unread);
        }
    }

    [Fact] // M53
    public void Rules_snoozes_and_the_money_folders_follow_a_folder()
    {
        using var store = Store();
        store.SetSetting(MailRuleSettings.SettingName, new MailRuleSettings { Rules = [new MailRule { Id = "r", AccountId = "a", Match = RuleMatch.Sender, Text = "x", MoveTo = "INBOX.Supplier invoices" }] });
        store.SetSetting(SnoozeSettings.SettingName, new SnoozeSettings { Snoozed = [new SnoozedMail { AccountId = "a", MessageId = "m", BackTo = "INBOX.Supplier invoices.Old", Until = Now }] });
        Assert.Equal(1, FolderFollowers.Follow(store, "a", "INBOX.Supplier invoices", "INBOX.Bills", "."));
        Assert.Equal("INBOX.Bills", store.GetSetting<MailRuleSettings>(MailRuleSettings.SettingName)!.Rules[0].MoveTo);
        Assert.Equal("INBOX.Bills.Old", store.GetSetting<SnoozeSettings>(SnoozeSettings.SettingName)!.Snoozed[0].BackTo);
        Assert.Equal("Bills", store.GetSetting<MoneySortSettings>(FolderFollowers.MoneySetting)!.For(MoneyKind.Invoice).Folder);
    }
}
