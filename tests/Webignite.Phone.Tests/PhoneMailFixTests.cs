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

    // A whole mail as the phone keeps it once it was opened or fetched ahead: the made-up server gives no mail's words.
    private void Keep(string folder, uint uid, string subject, int files = 0)
    {
        var mail = new System.Text.StringBuilder($"From: Leah Green <leah@greenway.example>\r\nTo: {eddie.Address}\r\nSubject: {subject}\r\n" +
            "MIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=\"b\"\r\n\r\n--b\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nHello Eddie.\r\n");
        for (var i = 1; i <= files; i++)
            mail.Append(System.Globalization.CultureInfo.InvariantCulture, $"--b\r\nContent-Type: image/png; name=\"photo{i}.png\"\r\nContent-Disposition: attachment; filename=\"photo{i}.png\"\r\n")
                .Append("Content-Transfer-Encoding: base64\r\n\r\n").Append(Convert.ToBase64String(new byte[300])).Append("\r\n");
        shell.Services.Store.SaveMailBody(eddie.Id, folder, uid, System.Text.Encoding.UTF8.GetBytes(mail.Append("--b--\r\n").ToString()));
    }

    [Fact]
    public async Task Opening_a_conversation_reads_every_mail_of_it_so_its_row_is_no_longer_unread()
    {
        // Leah wrote again before the first mail was read: one row in the list, two unread mails.
        var again = first.Write("INBOX", "to-eddie-again", "leah@greenway.example", eddie.Address, "Re: The contact form", Now.AddHours(-1), inReplyTo: "to-eddie");
        first.Unread.UnionWith([1, again]);
        var list = await Inbox();
        var row = Assert.Single(list.Mail);
        Assert.True(row is { IsConversation: true, Unread: true });
        Keep("INBOX", again, "Re: The contact form");

        await list.OpenCommand.ExecuteAsync(row);
        var reader = Assert.IsType<ReaderViewModel>(shell.Current);
        await reader.ShownAsync();

        await Until(() => first.Unread.Count == 0);
        Assert.True(shell.Back());
        await Until(() => list.Mail is [{ Unread: false }]);
        Assert.All(shell.Services.Store.ListMailSummaries(eddie.Id, "INBOX"), m => Assert.True(m.Seen));
    }

    [Fact]
    public async Task Sent_and_Drafts_name_who_a_mail_goes_to_rather_than_the_person_themselves_on_every_row()
    {
        first.Write("INBOX.Sent", "sent-to-leah", eddie.Address, "leah@greenway.example", "Your quote", Now.AddHours(-3));
        var sent = await Folder("INBOX.Sent");
        var row = Assert.Single(sent.Mail);
        Assert.True(row.IsOutgoing);
        Assert.Equal("To leah@greenway.example", row.From);
        Assert.Equal("leah@greenway.example", row.Face);

        // The inbox still says who a mail is from.
        var inbox = await Folder("INBOX");
        Assert.Equal("leah@greenway.example", Assert.Single(inbox.Mail).From);
        Assert.False(inbox.Mail[0].IsOutgoing);

        // A search names a sent mail the same way, wherever it is found from.
        inbox.Search = "quote";
        await Until(() => inbox.Mail is [{ Subject: "Your quote" }]);
        Assert.Equal("To leah@greenway.example", inbox.Mail[0].From);
    }

    [Fact]
    public async Task An_attachment_is_taken_out_of_its_mail_away_from_the_thread_that_draws_the_screen()
    {
        var list = await Inbox();
        Keep("INBOX", 1, "The contact form", files: 1);
        await list.OpenCommand.ExecuteAsync(list.Mail[0]);
        var reader = Assert.IsType<ReaderViewModel>(shell.Current);
        await reader.ShownAsync();
        var file = Assert.Single(reader.Attachments);

        // The screen's thread, standing still: nothing posted to it runs until it is let.
        var screen = new HeldScreen();
        var before = SynchronizationContext.Current;
        Task opening, saving;
        SynchronizationContext.SetSynchronizationContext(screen);
        try
        {
            opening = reader.OpenAttachmentCommand.ExecuteAsync(file);
            saving = reader.SaveAttachmentCommand.ExecuteAsync(file);
            // Neither has reached the phone yet: the mail is being taken apart elsewhere, and the tap has returned.
            Assert.Empty(phone.Opened);
            Assert.Empty(phone.Saved);
            screen.RunUntil(Task.WhenAll(opening, saving));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }
        Assert.Equal(["photo1.png"], phone.Opened);
        Assert.Equal(["photo1.png"], phone.Saved);
    }

    private MailFolder Kept(string path) => shell.Services.Store.ListMailFolders(eddie.Id).Single(f => f.Path == path);

    [Fact]
    public async Task Mailboxes_reads_the_folders_again_when_it_opens_and_says_what_is_unread_in_each()
    {
        await Inbox();
        // Since the mailbox was put on the phone: a Junk folder was made, and mail was filed in a folder never opened here.
        first.AddFolder("INBOX.Junk");
        first.AddFolder("INBOX.Clients");
        first.Unread.UnionWith([first.Add("INBOX.Clients", "from-a-client", 40), first.Add("INBOX.Clients", "from-another", 41)]);

        shell.OpenMailboxesCommand.Execute(null);
        var boxes = Assert.IsType<MailboxesViewModel>(shell.Current);
        await boxes.Folders;

        var rows = Assert.Single(boxes.Mailboxes).Folders;
        Assert.Equal(FolderRole.Junk, rows.Single(r => r.Folder.Path == "INBOX.Junk").Folder.Role);
        Assert.Equal("2", rows.Single(r => r.Folder.Path == "INBOX.Clients").Unread);
        // Only asked how much there is: none of that folder's mail was fetched for it.
        Assert.Empty(shell.Services.Store.ListMailSummaries(eddie.Id, "INBOX.Clients"));
    }

    [Fact]
    public async Task Mailboxes_pulled_down_reads_the_folders_again_and_says_when_a_server_cant_be_reached()
    {
        await Inbox();
        shell.OpenMailboxesCommand.Execute(null);
        var boxes = Assert.IsType<MailboxesViewModel>(shell.Current);
        await boxes.Folders;
        Assert.DoesNotContain(boxes.Mailboxes[0].Folders, r => r.Folder.Path == "INBOX.Banking");

        first.AddFolder("INBOX.Banking");
        await boxes.RefreshCommand.ExecuteAsync(null);
        Assert.Contains(boxes.Mailboxes[0].Folders, r => r.Folder.Path == "INBOX.Banking");
        Assert.False(boxes.IsBusy);
        Assert.Null(shell.Note);

        // A mailbox whose server nothing listens on: the rest is still read, and the problem is said.
        var away = Mailbox("away", "away@webignite.example", second, smtp.Port);
        shell.Services.Store.SaveMailAccount(away with { ImapPort = 1 });
        first.AddFolder("INBOX.Receipts");
        await boxes.RefreshCommand.ExecuteAsync(null);
        Assert.True(shell.Note?.IsProblem);
        Assert.Contains(boxes.Mailboxes.Single(m => m.Account.Id == eddie.Id).Folders, r => r.Folder.Path == "INBOX.Receipts");
    }

    [Fact]
    public async Task The_look_for_new_mail_reads_the_folder_list_too()
    {
        await Inbox();
        // The mailbox had no Junk folder when it was put on the phone; one was made since, and Archive was removed.
        first.AddFolder("INBOX.Junk");
        await shell.Services.MailAsync(mail => mail.DeleteFolderAsync(eddie, "INBOX.Archive"));
        shell.Services.Store.SaveMailFolder(new MailFolder { AccountId = eddie.Id, Path = "INBOX.Archive", Name = "Archive", Role = FolderRole.Archive });

        await PhoneMailCheck.RunAsync(shell.Services, TestContext.Current.CancellationToken);

        var paths = shell.Services.Store.ListMailFolders(eddie.Id).Select(f => f.Path).ToList();
        Assert.Contains("INBOX.Junk", paths);
        Assert.DoesNotContain("INBOX.Archive", paths);
        Assert.Equal(FolderRole.Junk, Kept("INBOX.Junk").Role);
    }

    [Fact]
    public async Task The_unread_counts_follow_what_is_read_and_filed_without_each_folder_being_checked_again()
    {
        var second = first.Write("INBOX", "to-eddie-2", "pieter@bramley.example", eddie.Address, "The hosting", Now.AddHours(-1));
        first.Unread.UnionWith([1, second]);
        var list = await Inbox();
        Assert.Equal(2, Kept("INBOX").Unread);
        Keep("INBOX", 1, "The contact form");

        // Read: one fewer in the inbox.
        await list.OpenCommand.ExecuteAsync(list.Mail.Single(m => m.Summary.Uid == 1));
        await Assert.IsType<ReaderViewModel>(shell.Current).ShownAsync();
        await Until(() => Kept("INBOX").Unread == 1);
        Assert.True(shell.Back());

        // The other, still unread, archived: it counts in Archive, which nothing has checked.
        await list.SwipedRightCommand.ExecuteAsync(list.Mail.Single(m => m.Summary.Uid == second));
        Assert.Equal(1, Kept("INBOX.Archive").Unread);
        await Until(() => Kept("INBOX").Unread == 0);

        // Undo: back in the inbox, and off Archive's count.
        await shell.Note!.ActCommand.ExecuteAsync(null);
        await Until(() => Kept("INBOX.Archive").Unread == 0 && Kept("INBOX").Unread == 1);
        // The server agrees: a check of the inbox, which mail coming back sets off, leaves the count as it is.
        await shell.BringAsync(eddie.Id);
        Assert.Equal(1, Kept("INBOX").Unread);
    }

    [Fact]
    public async Task The_counts_are_right_the_moment_a_move_is_done_whatever_check_is_waiting_behind_it()
    {
        first.Unread.Add(1);
        await Inbox();
        var mail = Assert.Single(shell.Services.Store.ListMailSummaries(eddie.Id, "INBOX", 10));
        // Counted as part of the move, before the mailbox is let go to a check, which keeps the server's own count.
        var moved = await shell.Services.MailAsync(m => m.ArchiveAsync(eddie, [mail]));
        Assert.Equal((0, 1), (Kept("INBOX").Unread, Kept("INBOX.Archive").Unread));
        await Task.WhenAll(shell.PutBackAsync(eddie, moved), shell.BringAsync(eddie.Id));
        Assert.Equal((1, 0), (Kept("INBOX").Unread, Kept("INBOX.Archive").Unread));
    }

    [Fact]
    public async Task With_no_junk_folder_known_the_note_says_how_to_have_the_folders_read_again()
    {
        var list = await Inbox();
        list.PickCommand.Execute(list.Mail[0]);
        await list.JunkPickedCommand.ExecuteAsync(null);
        Assert.Contains("Open Mailboxes and pull down", shell.Note?.Text, StringComparison.Ordinal);
        Assert.Equal(["to-eddie"], first.MessageIds("INBOX"));
    }

    /// <summary>Stands in for the thread that draws the screen: what is posted to it waits until it is run.</summary>
    private sealed class HeldScreen : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Work, object? State)> posted = [];

        public override void Post(SendOrPostCallback d, object? state) => posted.Add((d, state));

        public void RunUntil(Task done)
        {
            while (!done.IsCompleted)
                if (posted.TryTake(out var next, TimeSpan.FromMilliseconds(20)))
                    next.Work(next.State);
            done.GetAwaiter().GetResult();
        }
    }
}
