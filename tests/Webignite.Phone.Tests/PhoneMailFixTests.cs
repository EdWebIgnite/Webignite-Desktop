using Webignite.Core.Mail;
using Webignite.Phone.ViewModels;
using Webignite.Tests;

namespace Webignite.Phone.Tests;

/// <summary>
/// What the review of the phone's mail found, each against mail servers on this PC: two mailboxes with a server each,
/// and one server for outgoing mail.
/// </summary>
public sealed class PhoneMailFixTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(2));
    private static readonly string[] Folders = ["INBOX", "INBOX.Drafts", "INBOX.Sent", "INBOX.Archive", "INBOX.Trash"];

    private readonly PhoneMailTests.FixedClock clock = new(Now);
    private readonly StandInPhone phone = new();
    private readonly FakeImapServer first = new(Folders) { Idles = true };
    private readonly FakeImapServer second = new(Folders) { Idles = true };
    private readonly FakeSmtpServer smtp = new();
    private readonly List<PhoneShell> shells = [];
    private readonly PhoneShell shell;
    private readonly MailAccount eddie;

    public PhoneMailFixTests()
    {
        shell = Shell();
        eddie = Mailbox("eddie", "eddie@webignite.example", first, smtp.Port);
        first.Write("INBOX", "to-eddie", "leah@greenway.example", eddie.Address, "The contact form", Now.AddHours(-2));
    }

    private PhoneShell Shell()
    {
        var made = new PhoneShell(new PhoneServices(phone, clock) { FetchReleases = _ => Task.FromResult("[]") });
        // The Undo pause before sending passes at once; notes stay up until the next one.
        made.Wait = (time, cancel) => time == Webignite.Core.Phone.PhoneWriting.UndoFor ? Task.CompletedTask : Task.Delay(Timeout.Infinite, cancel);
        shells.Add(made);
        return made;
    }

    private MailAccount Mailbox(string id, string address, FakeImapServer server, int smtpPort)
    {
        var store = shell.Services.Store;
        var mailbox = store.SaveMailAccount(new MailAccount
        {
            Id = id, DisplayName = id, Address = address, ImapHost = "127.0.0.1", ImapPort = server.Port, SmtpHost = "127.0.0.1", SmtpPort = smtpPort,
            Created = Now.AddDays(shell.Services.Store.ListMailAccounts().Count),
        });
        phone.Secrets.Write(Webignite.Mail.MailService.SecretName(mailbox), "pw");
        foreach (var (path, name, role) in new[]
        {
            ("INBOX", "Inbox", FolderRole.Inbox), ("INBOX.Drafts", "Drafts", FolderRole.Drafts), ("INBOX.Sent", "Sent", FolderRole.Sent),
            ("INBOX.Archive", "Archive", FolderRole.Archive), ("INBOX.Trash", "Trash", FolderRole.Trash),
        })
            store.SaveMailFolder(new MailFolder { AccountId = id, Path = path, Name = name, Role = role });
        return mailbox;
    }

    private MailAccount Lucy()
    {
        var lucy = Mailbox("lucy", "lucy@webignite.example", second, smtp.Port);
        second.Write("INBOX", "to-lucy", "pieter@bramley.example", lucy.Address, "The hosting", Now.AddHours(-1));
        return lucy;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var one in shells)
            await one.DisposeAsync();
        await first.DisposeAsync();
        await second.DisposeAsync();
        await smtp.DisposeAsync();
        phone.Dispose();
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 1000 && !done(); i++)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(done());
    }

    private async Task<MailListViewModel> Inbox()
    {
        shell.Start();
        var list = Assert.IsType<MailListViewModel>(shell.Current);
        await Until(() => !list.IsBusy);
        return list;
    }

    private async Task<ComposeViewModel> Writing()
    {
        var list = await Inbox();
        list.WriteCommand.Execute(null);
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        (mail.To, mail.Subject, mail.Body) = ("leah@greenway.example", "Quote", "Here it is.");
        return mail;
    }

    private async Task<MailListViewModel> Folder(string path)
    {
        shell.ShowFolder(eddie, path);
        var list = Assert.IsType<MailListViewModel>(shell.Current);
        await Until(() => !list.IsBusy);
        return list;
    }

    [Fact]
    public async Task A_draft_kept_in_one_mailbox_is_never_looked_for_in_another_once_From_is_changed()
    {
        var lucy = Lucy();
        // The other mailbox has a draft of its own, at the number the first mailbox is about to give this mail.
        Assert.Equal(1u, second.Add("INBOX.Drafts", "lucys-own-draft"));
        var mail = await Writing();
        Assert.True(mail.CanPickFrom);

        // Off to another app with the mail half written: it is kept in the mailbox it goes from now.
        shell.WentAway(Now);
        await Until(() => mail.DraftUid == 1 && first.MessageIds("INBOX.Drafts").Count == 1);
        shell.CameBack(Now);

        // It is to go from the other mailbox after all, and Ignis goes out of sight again with more typed.
        mail.From = mail.Accounts.Single(a => a.Id == lucy.Id);
        mail.Body = "Here it is, from the right mailbox.";
        shell.WentAway(Now);
        await Until(() => second.MessageIds("INBOX.Drafts").Count == 2 && first.MessageIds("INBOX.Drafts").Count == 0);
        Assert.Contains("lucys-own-draft", second.MessageIds("INBOX.Drafts"));
        shell.CameBack(Now);

        // Sent from there: its own draft goes, and the other mailbox's stays.
        mail.SendCommand.Execute(null);
        await Until(() => smtp.Sent.Count == 1 && second.MessageIds("INBOX.Drafts").Count == 1);
        Assert.Equal(["lucys-own-draft"], second.MessageIds("INBOX.Drafts"));
        Assert.Empty(first.MessageIds("INBOX.Drafts"));
        Assert.Contains("From: lucy <lucy@webignite.example>", smtp.Sent[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_tapped_while_the_mail_is_still_going_to_Drafts_leaves_no_second_draft_behind()
    {
        var mail = await Writing();

        // Back from another app and Send at once: the copy kept as Ignis went out of sight is still on its way.
        shell.WentAway(Now);
        shell.CameBack(Now);
        mail.SendCommand.Execute(null);

        await Until(() => smtp.Sent.Count == 1 && first.MessageIds("INBOX.Drafts").Count == 0 && first.MessageIds("INBOX.Sent").Count == 1);
        await Until(() => shell.Note?.Text == "Sent.");
        Assert.Empty(first.MessageIds("INBOX.Drafts"));
    }

    [Fact]
    public async Task A_row_of_a_mailbox_taken_off_the_phone_never_acts_on_another_mailbox()
    {
        var lucy = Lucy();
        var list = await Inbox();
        Assert.True(list.IsAllInboxes);
        await Until(() => list.Mail.Count == 2);
        var hers = list.Mail.Single(r => r.Summary.AccountId == lucy.Id);
        // Both mails have the same folder and number, each in its own mailbox.
        Assert.Equal(("INBOX", 1u), (hers.Summary.Folder, hers.Summary.Uid));

        // Taken off as the PC's copy of the mailboxes says, with the list still showing its mail.
        await shell.Services.RemoveMailboxAsync(lucy);
        await list.SwipedRightCommand.ExecuteAsync(hers);

        Assert.Equal(["to-eddie"], first.MessageIds("INBOX"));
        Assert.Empty(first.MessageIds("INBOX.Archive"));
        Assert.Contains("no longer on this phone", shell.Note?.Text, StringComparison.Ordinal);

        // Nor is another mailbox's mail opened under its name.
        await list.OpenCommand.ExecuteAsync(hers);
        Assert.IsNotType<ReaderViewModel>(shell.Current);
    }

    [Fact]
    public async Task The_lists_follow_when_what_the_PC_sent_takes_a_mailbox_off_the_phone()
    {
        var lucy = Lucy();
        var list = await Inbox();
        await Until(() => list.Mail.Count == 2);

        await shell.Services.RemoveMailboxAsync(lucy);
        Assert.NotNull(shell.Services.MailboxesTaken);
        shell.Services.MailboxesTaken();

        // One mailbox is left, so its inbox is home, with only its own mail.
        await Until(() => shell.Current is MailListViewModel { IsAllInboxes: false, IsBusy: false });
        var inbox = Assert.IsType<MailListViewModel>(shell.Current);
        Assert.Equal(["The contact form"], inbox.Mail.Select(m => m.Subject));
    }

    [Fact]
    public async Task A_mail_that_didnt_go_is_said_until_it_is_read_and_again_at_the_next_start()
    {
        // Every note that goes by itself goes at once here; one that waits to be read stays.
        shell.Wait = (time, cancel) => time == Timeout.InfiniteTimeSpan ? Task.Delay(Timeout.Infinite, cancel) : Task.CompletedTask;
        // Nothing listens where this mailbox sends its mail.
        shell.Services.Store.SaveMailAccount(eddie with { SmtpPort = 1 });
        var mail = await Writing();
        mail.SendCommand.Execute(null);

        await Until(() => shell.Note is { IsProblem: true, ActionText: "OK" });
        Assert.StartsWith("\"Quote\": ", shell.Note!.Text, StringComparison.Ordinal);
        Assert.EndsWith("It's kept in Drafts.", shell.Note.Text, StringComparison.Ordinal);
        Assert.Single(first.MessageIds("INBOX.Drafts"));

        // Another note takes its place for a moment, and it is back.
        shell.Tell("Flagged.");
        await Until(() => shell.Note is { ActionText: "OK" } back && back.Text.StartsWith("\"Quote\": ", StringComparison.Ordinal));
        // Out of sight and back, it is still there.
        shell.WentAway(Now);
        shell.CameBack(Now);
        Assert.StartsWith("\"Quote\": ", shell.Note!.Text, StringComparison.Ordinal);

        // Ignis is closed without it being read: the next start says it again, until OK is tapped.
        await shell.DisposeAsync();
        var again = Shell();
        again.Start();
        Assert.StartsWith("\"Quote\": ", again.Note?.Text, StringComparison.Ordinal);
        await again.Note!.ActCommand.ExecuteAsync(null);
        Assert.Null(again.Note);
        again.Start();
        Assert.Null(again.Note);
    }

    [Fact]
    public async Task The_Drafts_list_shows_a_draft_as_it_was_kept_last_and_lets_go_of_it_once_it_is_sent()
    {
        var drafts = await Folder("INBOX.Drafts");
        Assert.Empty(drafts.Mail);

        // Written from the Drafts list and left with Back: it shows there once it is kept.
        drafts.WriteCommand.Execute(null);
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        (mail.To, mail.Subject, mail.Body) = ("leah@greenway.example", "Quote", "Here it is.");
        Assert.True(shell.Back());
        Assert.Same(drafts, shell.Current);
        await Until(() => drafts.Mail.Count == 1);
        Assert.Equal(1u, drafts.Mail[0].Summary.Uid);

        // Opened, changed and left again: the copy kept now is the one listed, not the one it took the place of.
        await drafts.OpenCommand.ExecuteAsync(drafts.Mail[0]);
        var opened = Assert.IsType<ComposeViewModel>(shell.Current);
        opened.Body = "Here it is, with the hosting as well.";
        Assert.True(shell.Back());
        await Until(() => drafts.Mail.Count == 1 && drafts.Mail[0].Summary.Uid == 2);
        Assert.Single(first.MessageIds("INBOX.Drafts"));

        // Sent from Drafts: it is off the list by itself.
        await drafts.OpenCommand.ExecuteAsync(drafts.Mail[0]);
        Assert.IsType<ComposeViewModel>(shell.Current).SendCommand.Execute(null);
        await Until(() => smtp.Sent.Count == 1 && drafts.Mail.Count == 0);
        Assert.Empty(first.MessageIds("INBOX.Drafts"));
    }
}
