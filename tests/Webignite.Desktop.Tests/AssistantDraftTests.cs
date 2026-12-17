using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Core.Mail;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;
using Webignite.Mail;

namespace Webignite.Desktop.Tests;

/// <summary>
/// A draft Claude or ChatGPT saved in Drafts (create_draft), opened from the Drafts folder with Edit draft: it opens
/// in the editor, says who drafted it, and every box, the writing, the quote and the attachments can be worked on.
/// </summary>
public sealed class AssistantDraftTests
{
    private static AppServices Demo(TestApp app)
    {
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        demo.ShowNote = (_, _, _) => { };
        TestApp.AddsAtOnce(demo);
        return demo;
    }

    /// <summary>Puts a draft in the demo mailbox's Drafts folder as create_draft saves one, and returns its summary.</summary>
    internal static MailSummary SaveAssistantDraft(AppServices demo, bool reply, uint uid = 1)
    {
        var account = demo.Store.ListMailAccounts().First(a => a.Id == DemoLoader.MailAccountId);
        var answered = demo.Store.ListMailSummaries(account.Id, "INBOX").OrderByDescending(m => m.Date).First();
        var draft = reply
            ? MailComposer.Reply(demo.Store.GetMailBody(account.Id, "INBOX", answered.Uid)!, account, [account.Address], all: true)
            : new OutgoingMail { AccountId = account.Id, To = [new("Lucy Field", "lucy@example.com")], Subject = "Brochure proofs" };
        draft = draft with
        {
            Cc = reply ? draft.Cc : [new(null, "priya@example.com")],
            Body = "Hi,\n\nThe proofs are attached. Shout if anything needs changing." + Replies.StartBody(account.Signature),
        };
        var message = MailComposer.Build(draft, account, files: [("proofs.pdf", "%PDF-1.4 proofs"u8.ToArray())]);
        message.Headers.Add(MailComposer.DraftedByHeader, "Claude");
        demo.Store.SaveMailBody(account.Id, "Drafts", uid, MailComposer.ToBytes(message));
        var summary = new MailSummary
        {
            AccountId = account.Id, Folder = "Drafts", Uid = uid, MessageId = message.MessageId, Date = message.Date,
            From = new MailPerson(account.DisplayName, account.Address), To = draft.To, Cc = draft.Cc, Subject = draft.Subject,
            Seen = true, HasAttachments = true, InReplyTo = draft.InReplyTo,
        };
        demo.Store.SaveMailSummaries([summary]);
        return summary;
    }

    private static async Task<MailViewModel> OpenDrafts(AppServices demo)
    {
        var mail = new MailViewModel(demo);
        var drafts = mail.Mailboxes.SelectMany(m => m.Folders)
            .First(f => f.Kind == FolderKind.Folder && f.Mailbox.Id == DemoLoader.MailAccountId && f.Path == "Drafts");
        mail.Open(drafts);
        await mail.Select(mail.Messages.First());
        for (var i = 0; i < 50 && mail.Reader is { IsLoading: true }; i++)
            await Task.Delay(10);
        return mail;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task An_assistant_s_draft_opens_from_Drafts_ready_to_change(bool reply) => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        demo.Settings.ComposeInWindow = false;
        SaveAssistantDraft(demo, reply);
        var mail = await OpenDrafts(demo);

        var reader = mail.Reader!;
        Assert.True(reader.IsDraft);
        Assert.True(reader.CanWrite);
        Assert.StartsWith("Claude drafted this", reader.DraftedBy, StringComparison.Ordinal);

        // One click on it in Drafts opened it in the editor, saying who drafted it.
        var composer = Assert.IsType<ComposeViewModel>(mail.Composer);
        Assert.Equal("Draft", composer.Heading);
        Assert.Equal("Claude", composer.DraftedBy);
        Assert.StartsWith("Drafted by Claude.", composer.DraftedByText, StringComparison.Ordinal);
        // Edit draft again brings the same one forward rather than opening a second copy.
        reader.EditDraftCommand.Execute(null);
        Assert.Same(composer, mail.Composer);
        Assert.Contains("The proofs are attached.", composer.Body, StringComparison.Ordinal);
        var signature = demo.Store.ListMailAccounts().First(a => a.Id == DemoLoader.MailAccountId).Signature!.Trim().Split('\n')[0];
        Assert.Single(composer.Body.Split(signature)[1..]);
        Assert.Equal("proofs.pdf", Assert.Single(composer.Attachments).Name);
        Assert.Equal(reply, composer.HasQuote);
        Assert.Equal(reply, !string.IsNullOrEmpty(composer.Subject) && composer.Subject.StartsWith("Re:", StringComparison.Ordinal));

        // Typed into, in a window of its own as the app shows it. Only opened, it has nothing to save.
        var window = new ComposeWindow(composer);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        Assert.False(composer.HasChanges, $"To '{composer.To}' Cc '{composer.Cc}' Subject '{composer.Subject}'");
        var editor = window.GetVisualDescendants().OfType<RichTextEditor>().First();
        editor.StartTyping();
        Dispatcher.UIThread.RunJobs();
        window.KeyTextInput("Morning! ");
        Dispatcher.UIThread.RunJobs();
        Assert.StartsWith("Morning! ", composer.Body, StringComparison.Ordinal);

        var subject = window.GetVisualDescendants().OfType<TextBox>().First(t => t.Text == composer.Subject && t.Parent is DockPanel);
        subject.Focus();
        subject.CaretIndex = subject.Text?.Length ?? 0;
        window.KeyTextInput(" today");
        Dispatcher.UIThread.RunJobs();
        Assert.EndsWith(" today", composer.Subject, StringComparison.Ordinal);
        Assert.True(composer.HasChanges);
        window.Leave();
        mail.Dispose();
    });

    [Fact]
    public Task A_draft_open_in_the_editor_is_listed_so_Claude_leaves_it_alone_and_a_newer_one_is_mentioned() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        demo.Settings.ComposeInWindow = false;
        SaveAssistantDraft(demo, reply: false);
        var mail = await OpenDrafts(demo);
        var composer = Assert.IsType<ComposeViewModel>(mail.Composer);

        var open = app.Store.GetSetting<List<DraftOpen>>(DraftsOpen.SettingName)!;
        Assert.Equal((DemoLoader.MailAccountId, 1u), (Assert.Single(open).AccountId, open[0].Uid));

        // Claude saves the same mail again: theirs goes beside it, and the mail being written says so.
        SaveAssistantDraft(demo, reply: false, uid: 2);
        mail.Reload();
        Assert.Contains("Claude saved a newer version of this mail in Drafts. This one stays as you have it.", composer.Message, StringComparison.Ordinal);
        Assert.False(composer.MessageIsProblem);
        Assert.Contains("The proofs are attached.", composer.Body, StringComparison.Ordinal);

        composer.DiscardCommand.Execute(null);
        Assert.Null(mail.Composer);
        Assert.Empty(app.Store.GetSetting<List<DraftOpen>>(DraftsOpen.SettingName)!);
        mail.Dispose();
    });

    [Fact]
    public Task With_another_mail_being_written_in_its_window_the_draft_says_so_and_Show_that_mail_brings_it_forward() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var brought = new List<ComposeViewModel>();
        demo.ShowComposer = _ => true;
        demo.HideComposer = _ => { };
        demo.BringComposerForward = c =>
        {
            brought.Add(c);
            return true;
        };
        SaveAssistantDraft(demo, reply: true);
        var mail = new MailViewModel(demo);
        mail.WriteCommand.Execute(null);
        var writing = Assert.IsType<ComposeViewModel>(mail.Composer);
        writing.Subject = "Something else";
        Assert.True(writing.HoldsWork);

        var drafts = mail.Mailboxes.SelectMany(m => m.Folders)
            .First(f => f.Kind == FolderKind.Folder && f.Mailbox.Id == DemoLoader.MailAccountId && f.Path == "Drafts");
        mail.Open(drafts);
        await mail.Select(mail.Messages.First());
        for (var i = 0; i < 50 && mail.Reader is { IsLoading: true }; i++)
            await Task.Delay(10);

        Assert.Same(writing, mail.Composer);
        var reader = mail.Reader!;
        Assert.True(reader.WritingElsewhere);
        reader.ShowWritingCommand.Execute(null);
        Assert.Equal([writing], brought);
        Assert.False(reader.WritingElsewhere);

        // Once that mail is closed, the draft opens.
        writing.DiscardCommand.Execute(null);
        reader.EditDraftCommand.Execute(null);
        Assert.Equal("Claude", Assert.IsType<ComposeViewModel>(mail.Composer).DraftedBy);
        mail.Dispose();
    });

    [Fact]
    public Task A_reply_Claude_prepared_opens_from_Overview_threaded_quoting_the_mail_and_saying_who_drafted_it() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        OutgoingMail? opened = null;
        demo.Go.ComposeMailAction = (mail, _, _, _) =>
        {
            opened = mail;
            return true;
        };
        var answered = app.Store.ListMailSummaries(DemoLoader.MailAccountId, "INBOX").OrderByDescending(m => m.Date).First();
        var proposal = new Webignite.Core.Assistants.AssistantProposal
        {
            Id = "p-reply", Kind = Webignite.Core.Assistants.ProposalKind.Reply, From = "ChatGPT", Created = DateTimeOffset.Now,
            Title = "Reply to " + answered.Subject, ReplyToAccount = answered.AccountId, ReplyToFolder = answered.Folder, ReplyToUid = answered.Uid,
            Body = "Hi,\n\nThanks, Friday works.",
        };
        app.Store.SetSetting("assistant-proposals", new List<Webignite.Core.Assistants.AssistantProposal> { proposal });

        Assert.Null(await demo.Proposals.ConfirmAsync(proposal));

        Assert.NotNull(opened);
        Assert.Equal(answered.MessageId, opened.InReplyTo);
        Assert.Contains(answered.MessageId, opened.References);
        Assert.NotNull(opened.Quote);
        Assert.Equal(answered.From!.Address, Assert.Single(opened.To).Address);
        Assert.StartsWith("Re:", opened.Subject, StringComparison.Ordinal);
        Assert.Equal("ChatGPT", opened.DraftedBy);
        Assert.DoesNotContain(demo.Proposals.Waiting, p => p.Id == "p-reply");
    });

    [Fact]
    public Task A_chase_Claude_prepared_opens_saying_who_drafted_it() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        OutgoingMail? opened = null;
        demo.Go.ComposeMailAction = (mail, _, _, _) =>
        {
            opened = mail;
            return true;
        };
        var proposal = new Webignite.Core.Assistants.AssistantProposal
        {
            Id = "p-chase", Kind = Webignite.Core.Assistants.ProposalKind.Chase, From = "Claude", Created = DateTimeOffset.Now,
            Title = "Chase the logo", To = "lucy@example.com", Subject = "Logo files", Body = "Hi Lucy,\n\nAny news on the logo?",
        };

        Assert.Null(await demo.Proposals.ConfirmAsync(proposal));
        Assert.Equal("Claude", opened!.DraftedBy);
        Assert.Equal("lucy@example.com", Assert.Single(opened.To).Address);
    });

    private static FolderNodeViewModel? FromAssistants(MailViewModel mail) =>
        mail.Mailboxes[0].Folders.FirstOrDefault(f => f.Kind == FolderKind.FromAssistants);

    [Fact]
    public Task From_Claude_and_ChatGPT_sits_on_top_with_a_count_only_while_something_waits() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        // The demo waits with a task, a chase and a meeting move: only the chase is mail.
        var mail = new MailViewModel(demo);
        var row = FromAssistants(mail);
        Assert.NotNull(row);
        Assert.Same(row, mail.Mailboxes[0].Folders[0]);
        Assert.Equal("1", row.UnreadText);

        SaveAssistantDraft(demo, reply: false);
        mail.Reload();
        Assert.Equal("2", FromAssistants(mail)!.UnreadText);

        app.Store.SetSetting("assistant-proposals", new List<Webignite.Core.Assistants.AssistantProposal>());
        app.Store.DeleteMailMessages(DemoLoader.MailAccountId, "Drafts", [1]);
        mail.Reload();
        Assert.Null(FromAssistants(mail));
        mail.Dispose();
    });

    [Fact]
    public Task Overview_builds_Waiting_for_you_to_confirm_only_while_something_waits() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var overview = new OverviewViewModel(demo);
        Assert.True(overview.HasProposals);
        var window = new Window { Width = 1200, Height = 900, Content = new OverviewView { DataContext = overview } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        FoldCard? Card() => window.GetVisualDescendants().OfType<FoldCard>().FirstOrDefault(c => c.Key == "overview.proposals");
        Assert.NotNull(Card());
        Assert.Contains(Card()!.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Confirm"));

        // Nothing waiting: the card isn't there at all, and comes back when something does.
        var waiting = demo.Proposals.Waiting;
        app.Store.SetSetting("assistant-proposals", new List<Webignite.Core.Assistants.AssistantProposal>());
        demo.Proposals.ChangedElsewhere();
        Dispatcher.UIThread.RunJobs();
        Assert.Null(Card());
        app.Store.SetSetting("assistant-proposals", waiting.ToList());
        demo.Proposals.ChangedElsewhere();
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(Card());
        window.Close();
    });

    [Fact]
    public Task It_lists_them_newest_first_opens_one_with_a_click_and_lets_them_go_with_Undo_in_step_with_Overview() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        demo.Settings.ComposeInWindow = false;
        var opened = new List<OutgoingMail>();
        demo.Go.ComposeMailAction = (m, _, _, _) =>
        {
            opened.Add(m);
            return true;
        };
        SaveAssistantDraft(demo, reply: false);
        var mail = new MailViewModel(demo);
        var overview = new OverviewViewModel(demo);
        var waiting = overview.Proposals.Count;
        mail.Open(FromAssistants(mail)!);

        Assert.True(mail.ShowsAssistants);
        Assert.Equal("From Claude and ChatGPT", mail.ListTitle);
        var items = mail.AssistantsPart.Items;
        Assert.Equal(2, items.Count);
        Assert.True(items[0].Entry.IsDraft);
        Assert.Equal("Delete draft", items[0].DismissText);
        Assert.Equal("Decline", items[1].DismissText);

        // Decline the chase: gone from here and from Overview; Undo brings it back to both.
        var chase = items[1].Entry.Proposal!;
        await items[1].DismissCommand.ExecuteAsync(null);
        Assert.Single(mail.AssistantsPart.Items);
        Assert.Equal("1", FromAssistants(mail)!.UnreadText);
        Assert.DoesNotContain(overview.Proposals, p => p.Title == chase.Title);
        Assert.Equal(waiting - 1, overview.Proposals.Count);
        Assert.True(demo.UndoLast());
        Assert.Equal(2, mail.AssistantsPart.Items.Count);
        Assert.Equal(waiting, overview.Proposals.Count);

        // Open the chase: it opens in Mail to send, saying who drafted it, and goes from both lists.
        await mail.AssistantsPart.Items.Single(i => !i.Entry.IsDraft).OpenCommand.ExecuteAsync(null);
        Assert.Equal("Claude", Assert.Single(opened).DraftedBy);
        Assert.Single(mail.AssistantsPart.Items);
        Assert.Equal(waiting - 1, overview.Proposals.Count);

        // Open the draft: one click, straight into the editor.
        await mail.AssistantsPart.Items[0].OpenCommand.ExecuteAsync(null);
        Assert.Equal("Claude", Assert.IsType<ComposeViewModel>(mail.Composer).DraftedBy);
        mail.Composer!.DiscardCommand.Execute(null);

        // Delete draft puts it in Trash, with Undo.
        await mail.AssistantsPart.Items[0].DismissCommand.ExecuteAsync(null);
        Assert.Empty(app.Store.ListMailSummaries(DemoLoader.MailAccountId, "Drafts"));
        Assert.True(mail.AssistantsPart.IsEmpty);
        Assert.True(mail.ShowsAssistants);
        Assert.True(demo.UndoLast());
        for (var i = 0; i < 50 && app.Store.ListMailSummaries(DemoLoader.MailAccountId, "Drafts").Count == 0; i++)
            await Task.Delay(10);
        Assert.Single(app.Store.ListMailSummaries(DemoLoader.MailAccountId, "Drafts"));
        overview.Dispose();
        mail.Dispose();
    });
}
