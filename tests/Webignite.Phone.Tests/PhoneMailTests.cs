using System.Text;
using Webignite.Core.Mail;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Tests;

/// <summary>Writing, answering, searching and filing mail on the phone, against a mail server nothing listens on.</summary>
public sealed class PhoneMailTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(2));

    /// <summary>What "GitHub" answers the update check with: nothing newer, unless a test says otherwise.</summary>
    private string Releases { get; set; } = "[]";

    private readonly StandInPhone phone = new();
    private readonly PhoneShell shell;
    private readonly MailAccount account;

    public PhoneMailTests()
    {
        shell = new PhoneShell(new PhoneServices(phone, new FixedClock(Now)) { FetchReleases = _ => Task.FromResult(Releases) });
        var store = shell.Services.Store;
        account = store.SaveMailAccount(new MailAccount
        {
            Id = Guid.NewGuid().ToString("N"),
            DisplayName = "Eddie",
            Address = "eddie@webignite.example",
            ImapHost = "127.0.0.1",
            ImapPort = 1,
            SmtpHost = "127.0.0.1",
            SmtpPort = 1,
            Signature = "Eddie\nWebignite",
        });
        phone.Secrets.Write(Webignite.Mail.MailService.SecretName(account), "pw");
        store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox });
        store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "Drafts", Name = "Drafts", Role = FolderRole.Drafts });
        store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "INBOX/Clients", Name = "Clients" });
        store.SaveMailSummaries([
            Summary("INBOX", 7, "Leah Green", "leah@greenway.example", "Contact form broken"),
            Summary("INBOX", 8, "Kendal Coffee", "accounts@kendal.example", "Re: Invoice INV-0107"),
        ]);
        store.SaveMailBody(account.Id, "INBOX", 7, Encoding.UTF8.GetBytes(
            "From: Leah Green <leah@greenway.example>\r\nTo: eddie@webignite.example\r\nSubject: Contact form broken\r\n" +
            "Date: Thu, 10 Dec 2026 06:00:00 +0000\r\nMessage-ID: <form@greenway.example>\r\nMIME-Version: 1.0\r\n" +
            "Content-Type: multipart/mixed; boundary=\"b\"\r\n\r\n--b\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n" +
            "Hi Eddie, the form on the contact page sends nothing.\r\n--b\r\nContent-Type: image/png; name=\"form.png\"\r\n" +
            "Content-Disposition: attachment; filename=\"form.png\"\r\nContent-Transfer-Encoding: base64\r\n\r\n" +
            Convert.ToBase64String(new byte[300]) + "\r\n--b--\r\n"));
        // The Undo pause before sending passes at once; notes stay up until the next one.
        shell.Wait = (time, cancel) => time == Webignite.Core.Phone.PhoneWriting.UndoFor ? Task.CompletedTask : Task.Delay(Timeout.Infinite, cancel);
    }

    private MailSummary Summary(string folder, uint uid, string name, string address, string subject) => new()
    {
        AccountId = account.Id,
        Folder = folder,
        Uid = uid,
        Date = Now.AddHours(-uid),
        From = new MailPerson(name, address),
        To = [new MailPerson("Eddie", "eddie@webignite.example")],
        Subject = subject,
        Seen = true,
    };

    private async Task<MailListViewModel> Inbox()
    {
        shell.Start();
        var list = Assert.IsType<MailListViewModel>(shell.Current);
        await Until(() => !list.IsBusy);
        return list;
    }

    private async Task<ReaderViewModel> Read(uint uid)
    {
        var list = await Inbox();
        await list.OpenCommand.ExecuteAsync(list.Mail.Single(m => m.Summary.Uid == uid));
        var reader = Assert.IsType<ReaderViewModel>(shell.Current);
        await reader.ShownAsync();
        return reader;
    }

    /// <summary>
    /// Waits for work against the mail server to end. Nothing listens there, but Windows takes about two seconds to give
    /// up on each try, so this allows half a minute.
    /// </summary>
    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 3000 && !done(); i++)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(done());
    }

    [Fact]
    public async Task A_reply_goes_to_the_sender_with_the_signature_and_leaving_it_untouched_keeps_nothing()
    {
        var reader = await Read(7);
        await reader.ReplyCommand.ExecuteAsync(null);
        var reply = Assert.IsType<ComposeViewModel>(shell.Current);
        Assert.Equal("Reply", reply.Title);
        Assert.Contains("leah@greenway.example", reply.To, StringComparison.Ordinal);
        Assert.Equal("Re: Contact form broken", reply.Subject);
        Assert.EndsWith("Eddie\nWebignite", reply.Body, StringComparison.Ordinal);
        Assert.Contains("sends nothing", reply.Quoted, StringComparison.Ordinal);
        Assert.False(reply.CanPickFrom);

        Assert.True(shell.Back());
        Assert.Same(reader, shell.Current);
        Assert.Null(shell.Note);
    }

    [Fact]
    public async Task A_forward_carries_the_attachment()
    {
        var reader = await Read(7);
        await reader.ForwardCommand.ExecuteAsync(null);
        var forward = Assert.IsType<ComposeViewModel>(shell.Current);
        Assert.Equal("Fwd: Contact form broken", forward.Subject);
        Assert.Equal("form.png", Assert.Single(forward.Files).Name);
    }

    [Fact]
    public async Task Leaving_a_typed_mail_keeps_it_in_Drafts_and_opens_it_again_when_that_fails()
    {
        var list = await Inbox();
        list.WriteCommand.Execute(null);
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        mail.Body = "Hi Lucy" + mail.Body;
        Assert.True(shell.Back());
        Assert.Equal("Kept in Drafts.", shell.Note?.Text);

        // Nothing listens on the mail server, so it can't be kept there: the mail comes back with what was typed.
        await Until(() => shell.Current == mail);
        Assert.True(mail.MessageIsProblem);
        Assert.StartsWith("Hi Lucy", mail.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_mail_to_nobody_or_a_wrong_address_isnt_sent()
    {
        var list = await Inbox();
        list.WriteCommand.Execute(null);
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        mail.SendCommand.Execute(null);
        Assert.Same(mail, shell.Current);
        Assert.Contains("at least one person", mail.Message, StringComparison.Ordinal);

        mail.To = "lucy@";
        mail.SendCommand.Execute(null);
        Assert.Same(mail, shell.Current);
        Assert.Contains("lucy@", mail.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_mail_that_mentions_an_attachment_but_has_none_asks_first()
    {
        var list = await Inbox();
        list.WriteCommand.Execute(null);
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        mail.To = "lucy@fairfield.example";
        mail.Body = "The quote is attached." + mail.Body;
        mail.SendCommand.Execute(null);
        Assert.True(mail.IsAskingNoAttachment);
        Assert.Same(mail, shell.Current);
        mail.KeepWritingCommand.Execute(null);
        Assert.False(mail.IsAskingNoAttachment);
    }

    [Fact]
    public async Task Send_waits_for_Undo_and_Undo_opens_the_mail_again_as_it_was()
    {
        shell.Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel);
        var list = await Inbox();
        list.WriteCommand.Execute(null);
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        mail.To = "lucy@fairfield.example";
        mail.Subject = "Saturday slots";
        mail.SendCommand.Execute(null);
        Assert.Same(list, shell.Current);
        var note = Assert.IsType<ShellNote>(shell.Note);
        Assert.Equal("Undo", note.ActionText);

        await note.ActCommand.ExecuteAsync(null);
        Assert.Same(mail, shell.Current);
        Assert.Equal("Saturday slots", mail.Subject);
        Assert.Contains("lucy@fairfield.example", mail.To, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_no_signal_at_all_the_mail_comes_back_up_rather_than_being_lost()
    {
        var list = await Inbox();
        list.WriteCommand.Execute(null);
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        mail.To = "lucy@fairfield.example";
        mail.Body = "See you on Saturday.";
        // No mail server answers here: nothing to send through, and nowhere to keep a draft.

        mail.SendCommand.Execute(null);
        Assert.Same(list, shell.Current);
        await Until(() => shell.Current == mail && mail.MessageIsProblem);

        Assert.Equal("See you on Saturday.", mail.Body);
        Assert.Contains("open again", mail.Message, StringComparison.Ordinal);
        Assert.Null(shell.Note);
    }

    [Fact]
    public async Task A_mail_still_going_when_Android_closed_Ignis_is_mentioned_once_at_the_next_start()
    {
        shell.Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel);
        var list = await Inbox();
        list.WriteCommand.Execute(null);
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        mail.To = "lucy@fairfield.example";
        mail.Subject = "Saturday slots";
        mail.SendCommand.Execute(null);

        // Closed by Android in the middle: the next start reads the same store.
        shell.Start();
        Assert.Contains("Saturday slots", shell.Note!.Text, StringComparison.Ordinal);
        Assert.Contains("Drafts", shell.Note.Text, StringComparison.Ordinal);
        shell.CloseNoteCommand.Execute(null);
        shell.Start();
        Assert.DoesNotContain("Saturday slots", shell.Note?.Text ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task Throwing_a_mail_away_asks_first()
    {
        var list = await Inbox();
        list.WriteCommand.Execute(null);
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        mail.Body = "Hi" + mail.Body;
        mail.ThrowAwayCommand.Execute(null);
        Assert.True(mail.IsAskingToThrowAway);
        Assert.Same(mail, shell.Current);
        await mail.ConfirmThrowAwayCommand.ExecuteAsync(null);
        Assert.Same(list, shell.Current);
        Assert.Equal("Thrown away.", shell.Note?.Text);
    }

    [Fact]
    public async Task Attach_adds_picked_files_but_not_past_what_mail_can_carry()
    {
        var list = await Inbox();
        list.WriteCommand.Execute(null);
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        phone.NextPick.Add(new PickedFile("logo.png", new byte[1000]));
        await mail.AttachCommand.ExecuteAsync(null);
        Assert.Equal("logo.png", Assert.Single(mail.Files).Name);

        phone.NextPick.Add(new PickedFile("video.mp4", new byte[19 * 1024 * 1024]));
        await mail.AttachCommand.ExecuteAsync(null);
        Assert.Single(mail.Files);
        Assert.True(mail.MessageIsProblem);

        mail.RemoveFileCommand.Execute(mail.Files[0]);
        Assert.Empty(mail.Files);
    }

    [Fact]
    public async Task An_attachment_opens_or_is_saved_on_the_phone()
    {
        var reader = await Read(7);
        var attachment = Assert.Single(reader.Attachments);
        await reader.OpenAttachmentCommand.ExecuteAsync(attachment);
        Assert.Equal(["form.png"], phone.Opened);
        await reader.SaveAttachmentCommand.ExecuteAsync(attachment);
        Assert.Equal(["form.png"], phone.Saved);
        Assert.Equal("Saved form.png.", shell.Note?.Text);
    }

    [Fact]
    public async Task Archiving_goes_back_to_the_list_at_once_and_without_a_connection_the_mail_comes_back_with_why()
    {
        shell.ShowFolder(account, "INBOX");
        var list = await Settled();
        await list.OpenCommand.ExecuteAsync(list.Mail.First(m => m.Summary.Uid == 7));
        var reader = Assert.IsType<ReaderViewModel>(shell.Current);

        // The list is back, without the mail, before the server has answered.
        var archiving = reader.ArchiveCommand.ExecuteAsync(null);
        Assert.Same(list, shell.Current);
        await archiving;

        Assert.True(shell.Note?.IsProblem);
        Assert.EndsWith("The mail is back where it was.", shell.Note?.Text, StringComparison.Ordinal);
        await list.MailChanged();
        Assert.Contains(list.Mail, m => m.Summary.Uid == 7);
    }

    [Fact]
    public async Task With_two_mailboxes_the_phone_opens_on_every_inbox_together_and_opens_mail_in_its_own_mailbox()
    {
        var store = shell.Services.Store;
        var accounts = store.SaveMailAccount(account with { Id = Guid.NewGuid().ToString("N"), Address = "accounts@webignite.example" });
        store.SaveMailFolder(new MailFolder { AccountId = accounts.Id, Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox });
        store.SaveMailSummaries([Summary("INBOX", 3, "Bank", "bank@bank.example", "Statement") with { AccountId = accounts.Id, Date = Now }]);

        shell.Home();
        var all = Assert.IsType<MailListViewModel>(shell.Current);
        Assert.True(all.IsAllInboxes);
        Assert.Equal("All inboxes", all.Title);
        // Its first look at the servers, started on opening, fails here as nothing listens; wait for it to finish.
        while (all.IsBusy)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.Equal(["Statement", "Contact form broken", "Re: Invoice INV-0107"], all.Mail.Select(m => m.Subject));
        Assert.Equal("accounts@webignite.example", all.Mail[0].FolderName);
        Assert.Equal("eddie@webignite.example", all.Mail[1].FolderName);

        await all.OpenCommand.ExecuteAsync(all.Mail[0]);
        Assert.Equal(accounts.Id, Assert.IsType<ReaderViewModel>(shell.Current).Account.Id);

        var mailboxes = new MailboxesViewModel(shell);
        await mailboxes.ShownAsync();
        Assert.True(mailboxes.HasAllInboxes);
    }

    [Fact]
    public async Task A_swiped_mail_leaves_the_list_and_comes_back_when_the_server_cant_be_reached()
    {
        shell.ShowFolder(account, "INBOX");
        var list = Assert.IsType<MailListViewModel>(shell.Current);
        // Its first look at the server, started on opening, fails here as nothing listens; wait for it to finish.
        while (list.IsBusy)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        var row = list.Mail.First(m => m.Summary.Uid == 7);

        await list.SwipedRightCommand.ExecuteAsync(row);
        Assert.Contains(list.Mail, m => m.Summary.Uid == 7);
        Assert.True(shell.Note?.IsProblem);

        await list.SwipedLeftCommand.ExecuteAsync(list.Mail.First(m => m.Summary.Uid == 7));
        Assert.Contains(list.Mail, m => m.Summary.Uid == 7);
    }

    [Fact]
    public async Task Swiping_mail_already_in_trash_says_to_open_it_to_delete_it_for_good()
    {
        var store = shell.Services.Store;
        store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "Trash", Name = "Trash", Role = FolderRole.Trash });
        store.SaveMailSummaries([Summary("Trash", 2, "Spam", "spam@spam.example", "Win")]);
        shell.ShowFolder(account, "Trash");
        var list = Assert.IsType<MailListViewModel>(shell.Current);
        // Its first look at the server, started on opening, fails here as nothing listens; wait for it to finish.
        while (list.IsBusy)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        await list.SwipedLeftCommand.ExecuteAsync(list.Mail.Single());
        Assert.Single(list.Mail);
        Assert.Equal("It's in Trash already. Open it to delete it for good.", shell.Note?.Text);
    }

    [Fact]
    public async Task Move_offers_the_other_folders_but_not_Drafts()
    {
        var reader = await Read(7);
        reader.PickFolderCommand.Execute(null);
        var picker = Assert.IsType<MovePickerViewModel>(shell.Current);
        Assert.Equal(["Clients"], picker.Folders.Select(f => f.Name));
    }

    [Fact]
    public async Task Search_finds_mail_kept_on_the_phone_and_clearing_it_shows_the_folder_again()
    {
        var list = await Inbox();
        Assert.Equal(2, list.Mail.Count);
        list.Search = "invoice";
        await Until(() => list.Mail.Count == 1);
        Assert.True(list.IsSearching);
        Assert.Equal("Inbox", list.Mail[0].FolderName);

        list.ClearSearchCommand.Execute(null);
        Assert.False(list.IsSearching);
        Assert.Equal(2, list.Mail.Count);
    }

    [Fact]
    public async Task A_draft_opens_to_carry_on_writing_it()
    {
        var store = shell.Services.Store;
        store.SaveMailSummaries([Summary("Drafts", 3, "Eddie", "eddie@webignite.example", "Quote for the new site")]);
        store.SaveMailBody(account.Id, "Drafts", 3, Encoding.UTF8.GetBytes(
            "From: Eddie <eddie@webignite.example>\r\nTo: Pieter <pieter@bramley.example>\r\nSubject: Quote for the new site\r\n" +
            "Content-Type: text/plain; charset=utf-8\r\n\r\nHi Pieter, the quote is below.\r\n"));
        shell.ShowFolder(account, "Drafts");
        var drafts = Assert.IsType<MailListViewModel>(shell.Current);
        await Until(() => !drafts.IsBusy);
        await drafts.OpenCommand.ExecuteAsync(Assert.Single(drafts.Mail));

        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        Assert.Equal("Draft", mail.Title);
        Assert.Contains("pieter@bramley.example", mail.To, StringComparison.Ordinal);
        Assert.StartsWith("Hi Pieter", mail.Body, StringComparison.Ordinal);
        Assert.Equal(3u, mail.DraftUid);
    }

    public async ValueTask DisposeAsync()
    {
        await shell.DisposeAsync();
        phone.Dispose();
    }

    internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.CreateCustomTimeZone("SAST", TimeSpan.FromHours(2), "SAST", "SAST");
    }

    /// <summary>The open list, once its first look at the server (which fails here, as nothing listens) is over.</summary>
    private async Task<MailListViewModel> Settled()
    {
        var list = Assert.IsType<MailListViewModel>(shell.Current);
        await list.MailChanged();
        while (list.IsBusy)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        return list;
    }

    [Fact]
    public async Task Tabs_and_the_list_are_kept_as_they_were_left()
    {
        shell.Home();
        var list = await Settled();
        var row = list.Mail[0];
        var gone = new List<PhonePage>();
        shell.Gone += gone.Add;

        await list.OpenCommand.ExecuteAsync(row);
        var reader = shell.Current!;
        Assert.True(shell.Back());
        Assert.Same(list, shell.Current);
        Assert.Equal([reader], gone);
        // The same row, not a new one in its place, so the list doesn't blink or lose its place.
        await list.MailChanged();
        Assert.Same(row, list.Mail[0]);

        shell.ShowBillingCommand.Execute(null);
        var billing = Assert.IsType<BillingViewModel>(shell.Current);
        shell.ShowMailCommand.Execute(null);
        Assert.Same(list, shell.Current);
        shell.ShowBillingCommand.Execute(null);
        Assert.Same(billing, shell.Current);
        Assert.Equal([reader], gone);

        // Short of memory, the phone gets back what isn't on the screen, and the tab opens anew next time.
        shell.LetGoOfUnused();
        Assert.Equal([reader, list], gone);
        shell.ShowMailCommand.Execute(null);
        Assert.NotSame(list, Assert.IsType<MailListViewModel>(shell.Current));
    }

    [Fact]
    public async Task Back_from_another_folder_goes_to_the_inbox_before_it_closes_the_app()
    {
        shell.ShowFolder(account, "INBOX/Clients");
        await Settled();
        Assert.True(shell.Back());
        Assert.Equal("INBOX", Assert.IsType<MailListViewModel>(shell.Current).Path);
        Assert.False(shell.Back());
    }

    [Fact]
    public async Task Scrolling_on_reaches_mail_past_the_first_few_hundred()
    {
        shell.Services.Store.SaveMailSummaries([.. Enumerable.Range(100, 700).Select(n =>
            Summary("INBOX", (uint)n, "Sender " + n, "sender@example.com", "Mail " + n))]);
        shell.ShowFolder(account, "INBOX");
        var list = await Settled();
        Assert.Equal(300, list.Mail.Count);
        await list.MoreAsync();
        Assert.Equal(600, list.Mail.Count);
        await list.MoreAsync();
        Assert.Equal(702, list.Mail.Count);
        Assert.Equal(702, list.Mail.Select(m => m.Summary.Uid).Distinct().Count());
    }

    [Fact]
    public async Task Scrolling_on_reaches_all_the_mail_on_the_phone_when_conversations_are_one_row()
    {
        // 700 mails in 350 conversations of two: far fewer rows than mails.
        shell.Services.Store.SaveMailSummaries([.. Enumerable.Range(100, 700).Select(n =>
            Summary("INBOX", (uint)n, "Sender", "sender@example.com", "Talk " + n / 2) with { MessageId = "m" + n, InReplyTo = n % 2 == 0 ? "m" + (n + 1) : null })]);
        shell.ShowFolder(account, "INBOX");
        var list = await Settled();
        var asked = list.Message;
        for (var scroll = 0; scroll < 3; scroll++)
            await list.MoreAsync();
        Assert.Equal(702, list.Mail.Sum(m => m.Conversation.Count));
        // The mail server, which can't be reached here, had no need to be asked for any of it.
        Assert.Equal(asked, list.Message);
    }

    [Fact]
    public async Task A_mail_opened_shows_read_in_the_list_straight_away()
    {
        shell.Services.Store.SaveMailSummaries([Summary("INBOX", 9, "Bank", "bank@bank.example", "Statement") with { Seen = false }]);
        shell.ShowFolder(account, "INBOX");
        var list = await Settled();
        var row = list.Mail.First(m => m.Summary.Uid == 9);
        Assert.True(row.Unread);
        using (shell.Services.Pending.Set(row.Summary, seen: true))
        {
            await list.MailChanged();
            Assert.False(row.Unread);
        }
        // The server said no: unread again.
        await list.MailChanged();
        Assert.True(row.Unread);
    }
}
