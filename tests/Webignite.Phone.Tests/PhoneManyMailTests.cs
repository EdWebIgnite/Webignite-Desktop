using Webignite.Core.Mail;
using Webignite.Mail;
using Webignite.Phone.ViewModels;
using Webignite.Tests;

namespace Webignite.Phone.Tests;

/// <summary>Several mails at once, the filters, swipes set in Settings, searching the server and mail as it lands, against a mail server on this PC.</summary>
public sealed class PhoneManyMailTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(2));

    private readonly SetClock clock = new(Now);
    private readonly StandInPhone phone = new();
    private readonly PhoneShell shell;
    private readonly FakeImapServer server = new("INBOX", "INBOX.Archive", "INBOX.Trash", "INBOX.Junk", "INBOX.Clients") { Idles = true };
    private readonly MailAccount account;

    public PhoneManyMailTests()
    {
        shell = new PhoneShell(new PhoneServices(phone, clock) { FetchReleases = _ => Task.FromResult("[]") });
        shell.Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel);
        account = Mailbox("eddie", "eddie@webignite.example", server.Port);
        for (var i = 1; i <= 4; i++)
            server.Write("INBOX", "mail" + i, "leah@greenway.example", account.Address, "Mail " + i, Now.AddHours(i - 10));
        server.Write("INBOX.Clients", "filed", "leah@greenway.example", account.Address, "Plans of last year", Now.AddDays(-300));
    }

    private MailAccount Mailbox(string id, string address, int port)
    {
        var store = shell.Services.Store;
        var mailbox = store.SaveMailAccount(new MailAccount
        {
            Id = id, DisplayName = id, Address = address, ImapHost = "127.0.0.1", ImapPort = port, SmtpHost = "127.0.0.1", SmtpPort = 1,
        });
        phone.Secrets.Write(Webignite.Mail.MailService.SecretName(mailbox), "pw");
        foreach (var (path, name, role) in new[]
        {
            ("INBOX", "Inbox", FolderRole.Inbox), ("INBOX.Archive", "Archive", FolderRole.Archive), ("INBOX.Trash", "Trash", FolderRole.Trash),
            ("INBOX.Junk", "Junk", FolderRole.Junk), ("INBOX.Clients", "Clients", FolderRole.Other),
        })
            store.SaveMailFolder(new MailFolder { AccountId = id, Path = path, Name = name, Role = role });
        return mailbox;
    }

    public async ValueTask DisposeAsync()
    {
        await shell.DisposeAsync();
        await server.DisposeAsync();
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

    private static string[] Subjects(MailListViewModel list) => [.. list.Mail.Select(m => m.Subject)];

    [Fact]
    public async Task Held_mails_are_picked_and_archived_together_and_undo_puts_them_all_back()
    {
        var list = await Inbox();
        Assert.Equal(["Mail 4", "Mail 3", "Mail 2", "Mail 1"], Subjects(list));

        list.PickCommand.Execute(list.Mail[0]);
        Assert.True(list.IsPicking);
        // From here a tap picks as well, rather than opening.
        await list.OpenCommand.ExecuteAsync(list.Mail[2]);
        Assert.Same(list, shell.Current);
        Assert.Equal("2 picked", list.PickedText);
        Assert.Equal([true, false, true, false], list.Mail.Select(m => m.IsPicked));

        await list.ArchivePickedCommand.ExecuteAsync(null);
        Assert.False(list.IsPicking);
        Assert.Equal("2 archived", shell.Note?.Text);
        Assert.Equal(["Mail 3", "Mail 1"], Subjects(list));
        Assert.Equal(["mail2", "mail4"], server.MessageIds("INBOX.Archive").Order());

        await shell.Note!.ActCommand.ExecuteAsync(null);
        await Until(() => server.MessageIds("INBOX").Count == 4);
        Assert.Empty(server.MessageIds("INBOX.Archive"));
    }

    [Fact]
    public async Task Back_stops_the_picking_before_it_leaves_and_all_can_be_picked()
    {
        var list = await Inbox();
        list.PickCommand.Execute(list.Mail[1]);
        list.PickAllCommand.Execute(null);
        Assert.Equal("4 picked", list.PickedText);
        Assert.True(shell.Back());
        Assert.False(list.IsPicking);
        Assert.DoesNotContain(list.Mail, m => m.IsPicked);
        Assert.False(shell.Back());

        // The last one let go of ends it too.
        list.PickCommand.Execute(list.Mail[1]);
        list.PickCommand.Execute(list.Mail[1]);
        Assert.False(list.IsPicking);
    }

    [Fact]
    public async Task Picked_mails_are_marked_flagged_moved_and_put_in_junk_together()
    {
        var list = await Inbox();
        async Task Pick(params int[] at)
        {
            foreach (var i in at)
                list.PickCommand.Execute(list.Mail[i]);
            await Task.CompletedTask;
        }

        await Pick(0, 1);
        Assert.Equal("Mark unread", list.PickedReadText);
        await list.MarkPickedCommand.ExecuteAsync(null);
        Assert.Equal(2, list.Mail.Count(m => m.Unread));
        await Pick(0, 1);
        Assert.Equal("Mark read", list.PickedReadText);
        await list.MarkPickedCommand.ExecuteAsync(null);
        Assert.DoesNotContain(list.Mail, m => m.Unread);

        await Pick(3);
        await list.FlagPickedCommand.ExecuteAsync(null);
        Assert.Equal(["Mail 1"], list.Mail.Where(m => m.Flagged).Select(m => m.Subject));

        await Pick(0, 1);
        list.MovePickedCommand.Execute(null);
        var picker = Assert.IsType<MovePickerViewModel>(shell.Current);
        Assert.Equal("Move 2 mails to", picker.Title);
        await picker.PickCommand.ExecuteAsync(picker.Folders.Single(f => f.Name == "Clients"));
        Assert.Same(list, shell.Current);
        Assert.Equal(["Mail 2", "Mail 1"], Subjects(list));
        Assert.Equal(3, server.MessageIds("INBOX.Clients").Count);

        await Pick(0);
        await list.JunkPickedCommand.ExecuteAsync(null);
        Assert.Equal(["mail2"], server.MessageIds("INBOX.Junk"));

        // Out of Junk again, back to the inbox.
        shell.ShowFolder(account, "INBOX.Junk");
        var junk = Assert.IsType<MailListViewModel>(shell.Current);
        await Until(() => !junk.IsBusy && junk.Mail.Count == 1);
        junk.PickCommand.Execute(junk.Mail[0]);
        await junk.JunkPickedCommand.ExecuteAsync(null);
        Assert.Contains("mail2", server.MessageIds("INBOX"));
        Assert.Empty(junk.Mail);
    }

    [Fact]
    public async Task Mail_picked_from_two_mailboxes_is_filed_in_each_ones_own_folders()
    {
        await using var second = new FakeImapServer("INBOX", "INBOX.Archive", "INBOX.Trash");
        var accounts = Mailbox("accounts", "accounts@webignite.example", second.Port);
        second.Write("INBOX", "statement", "bank@bank.example", accounts.Address, "Statement", Now);
        shell.Start();
        var all = Assert.IsType<MailListViewModel>(shell.Current);
        await Until(() => !all.IsBusy);
        Assert.Equal("Statement", all.Mail[0].Subject);

        all.PickCommand.Execute(all.Mail[0]);
        all.PickCommand.Execute(all.Mail[1]);
        all.MovePickedCommand.Execute(null);
        Assert.Same(all, shell.Current);
        Assert.Contains("one mailbox at a time", shell.Note?.Text, StringComparison.Ordinal);
        Assert.True(all.IsPicking);

        await all.TrashPickedCommand.ExecuteAsync(null);
        Assert.Equal("2 moved to Trash", shell.Note?.Text);
        Assert.Equal(["statement"], second.MessageIds("INBOX.Trash"));
        Assert.Equal(["mail4"], server.MessageIds("INBOX.Trash"));
    }

    [Fact]
    public async Task The_order_is_picked_above_the_list_and_kept_for_every_mail_list()
    {
        var list = await Inbox();
        Assert.Equal("Newest first", list.OrderText);

        list.ChooseOrderCommand.Execute(null);
        Assert.True(list.IsSorting);
        // Back closes the choice before anything else.
        Assert.True(shell.Back());
        Assert.False(list.IsSorting);

        await list.SortByCommand.ExecuteAsync(MailOrder.Oldest);
        Assert.Equal(["Mail 1", "Mail 2", "Mail 3", "Mail 4"], Subjects(list));
        Assert.Equal("Oldest first", list.OrderText);

        await shell.MarkMail(account, list.Mail[1].Summary, MailMark.Read, false);
        await list.SortByCommand.ExecuteAsync(MailOrder.UnreadFirst);
        Assert.Equal(["Mail 2", "Mail 4", "Mail 3", "Mail 1"], Subjects(list));

        // Kept on the phone, so the next list opened is in the same order.
        Assert.Equal(MailOrder.UnreadFirst, PhoneMailOrder.Get(shell.Services));
        var again = new MailListViewModel(shell, account, "INBOX");
        await again.Reload();
        Assert.Equal(["Mail 2", "Mail 4", "Mail 3", "Mail 1"], Subjects(again));
    }

    [Fact]
    public async Task A_new_order_shows_once_its_picking_is_done_though_the_list_is_read_again_meanwhile()
    {
        var list = await Inbox();
        foreach (var (order, first) in new[] { (MailOrder.Oldest, "Mail 1"), (MailOrder.Newest, "Mail 4"), (MailOrder.Oldest, "Mail 1"), (MailOrder.Newest, "Mail 4") })
        {
            var picking = list.SortByCommand.ExecuteAsync(order);
            // New mail came in at that very moment.
            var again = list.Reload();
            await picking;
            Assert.Equal(first, Subjects(list)[0]);
            await again;
        }
    }

    [Fact]
    public async Task The_filters_narrow_the_list_and_back_shows_it_all_again()
    {
        var list = await Inbox();
        await shell.MarkMail(account, list.Mail[1].Summary, MailMark.Read, false);
        await shell.MarkMail(account, list.Mail[2].Summary, MailMark.Important, true);

        list.ShowOnlyCommand.Execute(MailFilter.Unread);
        await Until(() => list.Mail.Count == 1);
        Assert.Equal(["Mail 3"], Subjects(list));
        list.ShowOnlyCommand.Execute(MailFilter.Important);
        await Until(() => list.Mail.Count == 1 && list.Mail[0].Flagged);
        Assert.Equal(["Mail 2"], Subjects(list));
        list.ShowOnlyCommand.Execute(MailFilter.Attachments);
        await Until(() => list.Mail.Count == 0);
        Assert.Equal(MailFilters.Empty(MailFilter.Attachments), list.EmptyText);

        Assert.True(shell.Back());
        await Until(() => list.Mail.Count == 4);
        Assert.False(shell.Back());
    }

    [Fact]
    public async Task Swipes_do_what_settings_says()
    {
        var list = await Inbox();
        Assert.Equal((SwipeDoes.Archive, SwipeDoes.Trash), (list.SwipeRightDoes, list.SwipeLeftDoes));
        var settings = new SettingsViewModel(shell);
        settings.SwipeRight = SettingsViewModel.SwipeChoices.ToList().IndexOf("Mark read or unread");
        settings.SwipeLeft = SettingsViewModel.SwipeChoices.ToList().IndexOf("Flag");
        Assert.Equal((SwipeDoes.Read, SwipeDoes.Flag), (list.SwipeRightDoes, list.SwipeLeftDoes));

        await list.SwipedRightCommand.ExecuteAsync(list.Mail[0]);
        Assert.True(list.Mail[0].Unread);
        await list.SwipedLeftCommand.ExecuteAsync(list.Mail[0]);
        Assert.True(list.Mail[0].Flagged);
        Assert.Equal(4, list.Mail.Count);
    }

    [Fact]
    public async Task Words_not_on_the_phone_are_looked_for_on_the_mail_server()
    {
        var list = await Inbox();
        list.Search = "leah";
        await Until(() => list.IsSearching && list.Mail.Count == 4);
        Assert.True(list.CanAskServer);
        await list.SearchServerCommand.ExecuteAsync(null);
        Assert.False(list.CanAskServer);
        var found = Assert.Single(list.Mail, m => m.Subject == "Plans of last year");
        Assert.Equal("Clients", found.FolderName);
        Assert.Equal(5, list.Mail.Count);

        // Filed from the results, it's gone from them too.
        await list.SwipedRightCommand.ExecuteAsync(found);
        Assert.DoesNotContain(list.Mail, m => m.Subject == "Plans of last year");
        Assert.Contains("filed", server.MessageIds("INBOX.Archive"));

        // Other words start afresh.
        list.Search = "nothing like it";
        await Until(() => list.Mail.Count == 0);
        Assert.True(list.CanAskServer);
        Assert.Equal("Nothing found in the mail on this phone.", list.EmptyText);
    }

    [Fact]
    public async Task New_mail_shows_as_it_lands_while_ignis_is_in_sight_and_not_while_it_is_away()
    {
        var list = await Inbox();
        server.Write("INBOX", "new", "leah@greenway.example", account.Address, "Just in", Now);
        await Until(() => list.Mail.Any(m => m.Subject == "Just in"));

        shell.WentAway(Now);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        server.Write("INBOX", "later", "leah@greenway.example", account.Address, "While away", Now);
        await Task.Delay(400, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(list.Mail, m => m.Subject == "While away");

        // Back in sight after a while it looks, and is watching again.
        shell.CameBack(Now.AddMinutes(2));
        server.Write("INBOX", "again", "leah@greenway.example", account.Address, "And again", Now);
        await Until(() => list.Mail.Any(m => m.Subject == "And again"));
        Assert.Contains(list.Mail, m => m.Subject == "While away");
    }

    [Fact]
    public async Task A_notifications_buttons_file_and_mark_the_mail_without_ignis_being_opened()
    {
        await Inbox();
        var services = shell.Services;
        Task<NoteOutcome> Press(uint uid, NoteButton button, string? words = null) =>
            PhoneMailActions.RunAsync(services, new Core.Phone.MailTarget(account.Id, "INBOX", uid), button, words, TestContext.Current.CancellationToken);

        Assert.True((await Press(1, NoteButton.Archive)).Done);
        Assert.Equal(["mail1"], server.MessageIds("INBOX.Archive"));
        Assert.True((await Press(2, NoteButton.Trash)).Done);
        Assert.Equal(["mail2"], server.MessageIds("INBOX.Trash"));
        Assert.True((await Press(3, NoteButton.Read)).Done);
        Assert.Contains(server.Marked, m => m.StartsWith("INBOX 3 +FLAGS", StringComparison.Ordinal) && m.Contains("Seen", StringComparison.Ordinal));

        // Filed already, from the PC or the app: nothing is tried, and it says so.
        var gone = await Press(1, NoteButton.Archive);
        Assert.False(gone.Done);
        Assert.False(gone.TryAgain);

        // Reply, Delete and Archive until Settings says Mark read.
        Assert.Equal([NoteButton.Reply, NoteButton.Trash, NoteButton.Archive], PhoneMailActions.Buttons(services));
        new SettingsViewModel(shell).NoteThird = 1;
        Assert.Equal([NoteButton.Reply, NoteButton.Trash, NoteButton.Read], PhoneMailActions.Buttons(services));
    }

    [Fact]
    public async Task A_reply_from_a_notification_that_cant_go_is_kept_in_drafts_and_never_sent_twice()
    {
        await Inbox();
        var store = shell.Services.Store;
        store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "INBOX.Drafts", Name = "Drafts", Role = FolderRole.Drafts });
        server.AddFolder("INBOX.Drafts");
        store.SaveMailBody(account.Id, "INBOX", 4, System.Text.Encoding.UTF8.GetBytes(
            "From: Leah Green <leah@greenway.example>\r\nTo: eddie@webignite.example\r\nSubject: Mail 4\r\nMessage-ID: <mail4>\r\n\r\nCan you call me?\r\n"));
        // Nothing listens where it would be sent.
        var went = await PhoneMailActions.RunAsync(shell.Services, new Core.Phone.MailTarget(account.Id, "INBOX", 4), NoteButton.Reply, "I'll call at two.", TestContext.Current.CancellationToken);
        Assert.False(went.Done);
        Assert.False(went.TryAgain);
        Assert.Contains("kept in Drafts", went.Problem, StringComparison.Ordinal);
        var draft = Assert.Single(server.Added);
        Assert.Equal("INBOX.Drafts", draft.Folder);
        Assert.Contains("Subject: Re: Mail 4", draft.Mail, StringComparison.Ordinal);
        Assert.Contains("leah@greenway.example", draft.Mail, StringComparison.Ordinal);
        Assert.Contains("call at two", draft.Mail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_conversation_is_one_row_that_is_filed_as_one_and_the_mail_shows_the_rest_of_it()
    {
        server.Write("INBOX", "ask", "thandi@karoo.example", account.Address, "Website care", Now.AddHours(-30));
        server.Write("INBOX", "again", "thandi@karoo.example", account.Address, "Re: Website care", Now.AddHours(-2), "ask");
        server.AddFolder("INBOX.Sent");
        shell.Services.Store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "INBOX.Sent", Name = "Sent", Role = FolderRole.Sent });
        shell.Services.Store.SaveMailSummaries([new MailSummary
        {
            AccountId = account.Id, Folder = "INBOX.Sent", Uid = 9, MessageId = "mine", InReplyTo = "ask", Subject = "Re: Website care", Date = Now.AddHours(-20),
            From = new MailPerson("Eddie", account.Address), To = [new MailPerson("Thandi", "thandi@karoo.example")], Seen = true,
        }]);
        var list = await Inbox();
        Assert.Equal(["Re: Website care", "Mail 4", "Mail 3", "Mail 2", "Mail 1"], Subjects(list));
        Assert.Equal("2", list.Mail[0].Count);
        Assert.Equal("", list.Mail[1].Count);

        shell.Services.Store.SaveMailBody(account.Id, "INBOX", list.Mail[0].Summary.Uid, System.Text.Encoding.UTF8.GetBytes("From: thandi@karoo.example\r\nSubject: Re: Website care\r\n\r\nHello\r\n"));
        await list.OpenCommand.ExecuteAsync(list.Mail[0]);
        var reader = Assert.IsType<ReaderViewModel>(shell.Current);
        await Until(() => reader.HasOthers);
        // Newest first, the answer sent from the PC among them.
        Assert.Equal(["You", "thandi@karoo.example"], reader.Others.Select(o => o.From));
        Assert.Equal("2 more in this conversation", reader.OthersText);

        await reader.ArchiveCommand.ExecuteAsync(null);
        Assert.Equal("2 archived", shell.Note?.Text);
        Assert.Equal(["again", "ask"], server.MessageIds("INBOX.Archive").Order());

        // Switched off in Settings, each mail has its own row.
        await shell.Note!.ActCommand.ExecuteAsync(null);
        await Until(() => server.MessageIds("INBOX").Count == 6);
        new SettingsViewModel(shell).Conversations = false;
        await list.Refresh();
        Assert.Equal(6, list.Mail.Count);
    }

    [Fact]
    public async Task Snoozed_undone_and_snoozed_again_for_later_a_mail_comes_back_at_the_later_time_only()
    {
        var list = await Inbox();
        async Task Snooze(bool last)
        {
            list.PickCommand.Execute(list.Mail.Single(m => m.Subject == "Mail 1"));
            list.SnoozePickedCommand.Execute(null);
            var times = Assert.IsType<PickTimeViewModel>(shell.Current);
            times.PickCommand.Execute(last ? times.Choices[^1] : times.Choices.First(c => c.Label.StartsWith("Tomorrow", StringComparison.Ordinal)));
            await Until(() => server.FolderPaths().Contains("INBOX.Snoozed") && server.MessageIds("INBOX.Snoozed").Count == 1 && list.Mail.Count == 3);
        }
        await Snooze(last: false);
        var first = Assert.Single(PhoneLater.Snoozes(shell.Services).Snoozed).Until;
        await shell.Note!.ActCommand.ExecuteAsync(null);
        await Until(() => server.MessageIds("INBOX").Count == 4 && list.Mail.Count == 4);

        await Snooze(last: true);
        var kept = Assert.Single(PhoneLater.Snoozes(shell.Services).Snoozed);
        Assert.True(kept.Until > first);

        // At the first time it stays away.
        clock.Time = first.AddMinutes(1);
        await PhoneLater.RunDueAsync(shell.Services, TestContext.Current.CancellationToken);
        Assert.Single(server.MessageIds("INBOX.Snoozed"));
    }

    [Fact]
    public async Task A_snoozed_mail_goes_away_and_comes_back_unread_on_top_when_its_time_comes()
    {
        var list = await Inbox();
        list.PickCommand.Execute(list.Mail[3]);
        list.SnoozePickedCommand.Execute(null);
        var times = Assert.IsType<PickTimeViewModel>(shell.Current);
        times.PickCommand.Execute(times.Choices.First(c => c.Label.StartsWith("Tomorrow", StringComparison.Ordinal)));
        Assert.Same(list, shell.Current);
        await Until(() => server.FolderPaths().Contains("INBOX.Snoozed") && server.MessageIds("INBOX.Snoozed").Count == 1);
        await Until(() => list.Mail.Count == 3 && phone.Looks.Count > 0);
        Assert.StartsWith("Snoozed until tomorrow", shell.Note?.Text, StringComparison.Ordinal);
        var back = Assert.Single(phone.Looks);
        Assert.Equal(new DateTime(2026, 12, 11, 8, 0, 0), back.DateTime);

        // Not yet.
        clock.Time = back.AddMinutes(-5);
        await PhoneLater.RunDueAsync(shell.Services, TestContext.Current.CancellationToken);
        Assert.Single(server.MessageIds("INBOX.Snoozed"));

        clock.Time = back.AddMinutes(1);
        await PhoneLater.RunDueAsync(shell.Services, TestContext.Current.CancellationToken);
        Assert.Empty(server.MessageIds("INBOX.Snoozed"));
        await list.Refresh();
        Assert.Equal("Mail 1", list.Mail[0].Subject);
        Assert.Empty(PhoneLater.Snoozes(shell.Services).Snoozed);
    }

    [Fact]
    public async Task A_time_that_has_passed_isnt_taken()
    {
        await Inbox();
        DateTimeOffset? picked = null;
        var times = new PickTimeViewModel(shell, "Send later", "Send it then", when => picked = when);
        shell.Go(times);
        (times.Day, times.Time) = (Now, TimeSpan.FromHours(8));
        times.PickOwnCommand.Execute(null);
        Assert.Null(picked);
        Assert.True(times.MessageIsProblem);
        times.Time = new TimeSpan(16, 30, 0);
        times.PickOwnCommand.Execute(null);
        Assert.Equal(new DateTime(2026, 12, 10, 16, 30, 0), picked?.DateTime);
        Assert.NotSame(times, shell.Current);
    }

    private async Task<ComposeViewModel> Drafting()
    {
        shell.Services.Store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "INBOX.Drafts", Name = "Drafts", Role = FolderRole.Drafts });
        server.AddFolder("INBOX.Drafts");
        var list = await Inbox();
        list.WriteCommand.Execute(null);
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        (mail.To, mail.Subject, mail.Body) = ("leah@greenway.example", "Quote", "Here it is.");
        return mail;
    }

    [Fact]
    public async Task A_mail_half_written_is_in_drafts_once_ignis_is_out_of_sight_and_stays_one_draft()
    {
        var mail = await Drafting();

        // Off to another app to copy something: Android may close Ignis there.
        shell.WentAway(Now);
        await Until(() => server.MessageIds("INBOX.Drafts").Count == 1);
        Assert.Same(mail, shell.Current);

        // Back, more is typed, and away again: still the one draft, with the newer words.
        shell.CameBack(Now);
        mail.Body = "Here it is, with the hosting as well.";
        shell.WentAway(Now);
        await Until(() => mail.DraftUid is { } uid && server.MessageIds("INBOX.Drafts").Count == 1 && uid > 1);
        // Nothing changed since: nothing is saved again.
        var kept = mail.DraftUid;
        shell.CameBack(Now);
        shell.WentAway(Now);
        Assert.Equal(kept, mail.DraftUid);
    }

    [Fact]
    public async Task A_mail_set_to_go_later_waits_in_drafts_and_is_tried_when_its_time_comes()
    {
        var mail = await Drafting();
        await mail.SendAt(Now.AddHours(3));
        Assert.IsType<MailListViewModel>(shell.Current);
        Assert.StartsWith("It goes today at 12:00", shell.Note?.Text, StringComparison.Ordinal);
        Assert.Single(server.MessageIds("INBOX.Drafts"));
        var send = Assert.Single(PhoneLater.Sends(shell.Services));
        Assert.Equal("Quote", send.Subject);
        Assert.Equal([Now.AddHours(3)], phone.Looks);

        // Nothing listens where it would be sent: it stays set, and that is said once.
        clock.Time = Now.AddHours(3);
        var said = Assert.Single(await PhoneLater.RunDueAsync(shell.Services, TestContext.Current.CancellationToken));
        Assert.Contains("hasn't gone yet", said.Title, StringComparison.Ordinal);
        Assert.Single(PhoneLater.Sends(shell.Services));
        Assert.Empty(await PhoneLater.RunDueAsync(shell.Services, TestContext.Current.CancellationToken));

        // In Drafts it says when it goes, and opening it to write on takes that off.
        shell.ShowFolder(account, "INBOX.Drafts");
        var drafts = Assert.IsType<MailListViewModel>(shell.Current);
        await Until(() => !drafts.IsBusy && drafts.Mail.Count == 1);
        Assert.StartsWith("Goes today", drafts.Mail[0].FolderName, StringComparison.Ordinal);
        await drafts.OpenCommand.ExecuteAsync(drafts.Mail[0]);
        Assert.IsType<ComposeViewModel>(shell.Current);
        Assert.Empty(PhoneLater.Sends(shell.Services));
    }

    [Fact]
    public async Task Undo_puts_back_the_part_of_the_mail_that_did_go_when_the_server_stopped_half_way()
    {
        var list = await Inbox();
        await shell.Services.MailAsync(service => service.SyncFolderAsync(account, "INBOX.Clients", cancel: TestContext.Current.CancellationToken));
        var filed = Assert.Single(shell.Services.Store.ListMailSummaries(account.Id, "INBOX.Clients"));
        var newest = list.Mail[0].Summary;
        server.StuckFolder = "INBOX.Clients";

        await shell.TrashMail([new(account, newest), new(account, filed)]);
        Assert.Equal(["mail4"], server.MessageIds("INBOX.Trash"));
        Assert.Contains("Only 1 of 2 moved.", shell.Note?.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("The mail is back where it was", shell.Note?.Text, StringComparison.Ordinal);

        // The note about the part that stayed has the Undo for the part that went.
        Assert.Equal("Undo", shell.Note!.ActionText);
        await shell.Note.ActCommand.ExecuteAsync(null);
        await Until(() => server.MessageIds("INBOX").Count == 4);
        Assert.Empty(server.MessageIds("INBOX.Trash"));
        Assert.Equal(["filed"], server.MessageIds("INBOX.Clients"));
    }

    [Fact]
    public async Task Undo_tapped_before_the_server_stopped_half_way_puts_back_the_part_that_went()
    {
        var list = await Inbox();
        await shell.Services.MailAsync(service => service.SyncFolderAsync(account, "INBOX.Clients", cancel: TestContext.Current.CancellationToken));
        var filed = Assert.Single(shell.Services.Store.ListMailSummaries(account.Id, "INBOX.Clients"));
        server.StuckFolder = "INBOX.Clients";
        var moving = shell.TrashMail([new(account, list.Mail[0].Summary), new(account, filed)]);
        await shell.Note!.ActCommand.ExecuteAsync(null);
        await moving;
        await Until(() => server.MessageIds("INBOX").Count == 4);
        Assert.Empty(server.MessageIds("INBOX.Trash"));
    }

    [Fact]
    public async Task One_mailbox_that_cant_be_reached_doesnt_hide_what_the_others_found_on_the_server()
    {
        var gone = Mailbox("accounts", "accounts@webignite.example", 1);
        var list = await Inbox();
        Assert.True(list.IsAllInboxes);
        list.Search = "leah";
        await Until(() => list.IsSearching && list.Mail.Count == 4);
        await list.SearchServerCommand.ExecuteAsync(null);
        Assert.Single(list.Mail, m => m.Subject == "Plans of last year");
        // The other one is still said, and can be asked again.
        Assert.True(list.MessageIsProblem);
        Assert.True(list.CanAskServer);
        Assert.NotEqual(account.Id, gone.Id);
    }

    [Fact]
    public async Task Back_while_a_mail_is_set_to_go_later_leaves_one_draft_and_the_screen_behind_it()
    {
        var mail = await Drafting();
        var setting = mail.SendAt(Now.AddHours(3));
        Assert.True(shell.Back());
        var list = Assert.IsType<MailListViewModel>(shell.Current);
        shell.Go(new SettingsViewModel(shell));
        await setting;
        await Until(() => server.MessageIds("INBOX.Drafts").Count == 1);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        // Settings, opened meanwhile, stays; the mail is in Drafts once and set to go.
        Assert.IsType<SettingsViewModel>(shell.Current);
        Assert.Single(server.MessageIds("INBOX.Drafts"));
        Assert.Equal(mail.DraftUid, Assert.Single(PhoneLater.Sends(shell.Services)).DraftUid);
        Assert.True(shell.Back());
        Assert.Same(list, shell.Current);
    }

    [Fact]
    public async Task A_mail_set_to_go_later_that_is_gone_from_drafts_isnt_sent()
    {
        var mail = await Drafting();
        await mail.SendAt(Now.AddHours(3));
        await shell.Services.MailAsync(service => service.DeleteDraftAsync(account, mail.DraftUid!.Value));
        clock.Time = Now.AddHours(4);
        var said = Assert.Single(await PhoneLater.RunDueAsync(shell.Services, TestContext.Current.CancellationToken));
        Assert.Contains("wasn't sent", said.Title, StringComparison.Ordinal);
        Assert.Empty(PhoneLater.Sends(shell.Services));
    }

    [Fact] // X106
    public async Task Mails_set_for_later_that_didnt_go_are_said_until_they_are_read()
    {
        await Inbox();
        foreach (var to in new[] { "Leah", "Piet" })
            PhoneLater.SendAt(shell.Services, new ScheduledSend { Id = to, AccountId = "gone", DraftUid = to == "Leah" ? 1u : 2u, SendAt = Now, To = to, Subject = "Quote for " + to });
        await shell.CatchUpAsync();
        Assert.StartsWith("2 mails didn't go as they should.", shell.Note!.Text, StringComparison.Ordinal);
        Assert.Contains("isn't on this phone any more", shell.Note.Text, StringComparison.Ordinal);
        Assert.Equal(2, shell.NotSentYet.Count);
        await shell.Note.Act();
        Assert.Empty(shell.NotSentYet);
    }

    [Fact]
    public async Task A_send_android_stopped_halfway_is_said_and_never_sent_again()
    {
        await Inbox();
        shell.Services.Store.SetSetting("phone-send-later-going", new ScheduledSend { Id = "x", AccountId = account.Id, DraftUid = 1, SendAt = Now, To = "Leah", Subject = "Quote" });
        var said = Assert.Single(await PhoneLater.RunDueAsync(shell.Services, TestContext.Current.CancellationToken));
        Assert.Contains("may not have gone", said.Title, StringComparison.Ordinal);
        Assert.Empty(await PhoneLater.RunDueAsync(shell.Services, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_saved_reply_goes_in_at_the_cursor_with_the_name_and_a_photo_is_attached()
    {
        var mail = await Drafting();
        mail.To = "Leah Green <leah@greenway.example>, ";
        mail.PickSavedReplyCommand.Execute(null);
        var replies = Assert.IsType<SavedRepliesViewModel>(shell.Current);
        Assert.Equal("Here it is.", replies.Text);
        replies.AddCommand.Execute(null);
        Assert.True(replies.MessageIsProblem); // no name yet
        (replies.Name, replies.Text) = ("Thanks", "Hi {name}, thanks. ");
        replies.AddCommand.Execute(null);
        mail.Caret = 0;
        replies.UseCommand.Execute(Assert.Single(replies.Replies));
        Assert.Same(mail, shell.Current);
        Assert.Equal("Hi Leah, thanks.Here it is.", mail.Body);

        phone.NextPhoto = new PickedFile("Photo.jpg", new byte[100]);
        await mail.TakePhotoCommand.ExecuteAsync(null);
        Assert.Equal("Photo.jpg", Assert.Single(mail.Files).Name);
    }

    [Theory]
    [InlineData("<mailto:off@list.example?subject=Take%20me%20off>, <https://list.example/off?u=1>", "https://list.example/off?u=1", null, null)]
    [InlineData("<mailto:off@list.example?subject=Take%20me%20off>", null, "off@list.example", "Take me off")]
    [InlineData("nonsense", null, null, null)]
    public void A_newsletter_says_how_to_be_taken_off_its_list(string header, string? page, string? address, string? subject)
    {
        var off = MailReader.Unsubscribe(System.Text.Encoding.UTF8.GetBytes($"From: a@list.example\r\nSubject: News\r\nList-Unsubscribe: {header}\r\n\r\nHello\r\n"));
        Assert.Equal((page, address, subject), (off?.Page?.AbsoluteUri, off?.Address, off?.Subject));
    }

    private sealed class SetClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Time { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Time.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("sast", now.Offset, "SAST", "SAST");
    }
}
