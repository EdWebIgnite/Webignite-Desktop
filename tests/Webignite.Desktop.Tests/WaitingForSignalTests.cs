using Webignite.Core.Documents;
using Webignite.Desktop.ViewModels;
using Webignite.Services;

namespace Webignite.Desktop.Tests;

/// <summary>Made final with no signal: it waits, locked, and gets its number by itself once the sync server answers.</summary>
public sealed class WaitingForSignalTests
{
    private static readonly GivenNumber NoSignal = new(null, NumberSource.NoSignal, NumberGiver.NoSignal);

    private static DocumentEditorViewModel Ready(TestApp app, DocumentKind kind = DocumentKind.Invoice)
    {
        app.Services.Settings.Documents = app.Services.Settings.Documents with { MakeInWebignite = true };
        app.Services.AskNumber = (_, _, _, _) => Task.FromResult(NoSignal);
        var editor = new DocumentEditorViewModel(kind, app.Services, () => { });
        editor.CustomerName = "Karoo Coffee Roasters";
        editor.Lines[0].Description = "Website hosting";
        editor.Lines[0].Price = "450";
        return editor;
    }

    [Fact]
    public Task With_no_signal_it_waits_locked_and_is_numbered_once_the_server_answers() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var notes = new List<string>();
        app.Services.ShowNote = (title, _, _) => notes.Add(title);
        var editor = Ready(app);
        await editor.IssueOnlyCommand.ExecuteAsync(null);

        Assert.True(editor.IsWaiting);
        Assert.False(editor.IsIssued);
        Assert.False(editor.CanType);
        Assert.False(editor.ShowIssue);
        Assert.Contains("gets its number by itself", editor.XeroMessage, StringComparison.Ordinal);
        Assert.StartsWith("Waiting for signal since", editor.WaitingLine, StringComparison.Ordinal);
        var stored = app.Services.Documents.List(DocumentKind.Invoice).Single();
        Assert.Equal(WaitingForSignal.Label, Receivables.StatusText(stored, DateOnly.FromDateTime(DateTime.Today)));

        // Still no signal: it stays waiting and notes the try.
        await app.Services.Signal.RunAsync();
        Assert.NotNull(app.Services.Documents.Get(stored.Id)!.Waiting!.Tried);

        // Signal: the server gives the number and it's made final, with a note.
        app.Services.AskNumber = (_, _, _, _) => Task.FromResult(new GivenNumber("INV-0042", NumberSource.Server));
        app.Services.Documents.Change(stored.Id, s => s with { Waiting = s.Waiting! with { Tried = null } });
        await app.Services.Signal.RunAsync();
        var issued = app.Services.Documents.Get(stored.Id)!;
        Assert.Equal((DocumentStatus.Issued, "INV-0042"), (issued.Status, issued.Own!.Number));
        Assert.Null(issued.Waiting);
        Assert.Contains("INV-0042 is made final", notes);

        editor.HeardChange();
        Assert.True(editor.IsIssued);
        Assert.False(editor.IsWaiting);
        Assert.Equal("INV-0042", editor.Title);
    });

    [Fact]
    public Task Stop_waiting_makes_it_a_draft_again() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var editor = Ready(app, DocumentKind.Quote);
        await editor.IssueOnlyCommand.ExecuteAsync(null);
        Assert.True(editor.IsWaiting);

        editor.StopWaitingCommand.Execute(null);
        Assert.False(editor.IsWaiting);
        Assert.True(editor.CanType);
        Assert.True(editor.ShowIssue);
        Assert.Null(app.Services.Documents.List(DocumentKind.Quote).Single().Waiting);
        // Nothing left for the queue to do.
        Assert.False(app.Services.Signal.Any());
    });

    [Fact]
    public Task Email_with_no_mailbox_still_waits_but_only_for_its_number() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var editor = Ready(app);
        await editor.IssueCommand.ExecuteAsync(null);

        Assert.True(editor.IsWaiting);
        Assert.Contains(MailDrafts.NoInvoiceMailbox, editor.XeroMessage, StringComparison.Ordinal);
        Assert.False(app.Services.Documents.List(DocumentKind.Invoice).Single().Waiting!.Email);
    });

    [Fact]
    public Task A_mail_that_cant_go_leaves_it_final_and_says_so() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var notes = new List<(string Title, string Text)>();
        app.Services.ShowNote = (title, text, _) => notes.Add((title, text));
        var editor = Ready(app);
        await editor.IssueOnlyCommand.ExecuteAsync(null);
        var id = app.Services.Documents.List(DocumentKind.Invoice).Single().Id;
        // Set to be mailed, but no mailbox is set up to send invoices from.
        app.Services.Documents.Change(id, s => s with { Waiting = s.Waiting! with { Email = true, To = "accounts@karoo.co.za" } });

        app.Services.AskNumber = (_, _, _, _) => Task.FromResult(new GivenNumber(null, NumberSource.Here));
        await app.Services.Signal.RunAsync();

        var issued = app.Services.Documents.Get(id)!;
        Assert.Equal((DocumentStatus.Issued, "INV-0001"), (issued.Status, issued.Own!.Number));
        Assert.Null(issued.Delivery.Emailed);
        var note = Assert.Single(notes);
        Assert.Equal("INV-0001 is made final", note.Title);
        Assert.Contains("its mail couldn't go", note.Text, StringComparison.Ordinal);
    });

    [Fact]
    public Task The_mail_is_built_from_the_invoice_mailbox_and_a_refused_send_is_told() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Store.SaveMailAccount(new Webignite.Core.Mail.MailAccount
        {
            Id = "accounts", DisplayName = "Accounts", Address = "accounts@webignite.co.za",
            ImapHost = "mail.example", SmtpHost = "mail.example", SendsInvoices = true, Signature = "Kind regards\nEddie",
        });
        var notes = new List<(string Title, string Text)>();
        app.Services.ShowNote = (title, text, _) => notes.Add((title, text));
        var karoo = app.Services.Clients.Add("Karoo Coffee Roasters");
        app.Services.Clients.SaveDetails(karoo with { Email = "accounts@karoo.co.za" });
        var editor = Ready(app);
        await editor.IssueCommand.ExecuteAsync(null);
        var waiting = app.Services.Documents.List(DocumentKind.Invoice).Single();
        Assert.Equal((true, "accounts@karoo.co.za"), (waiting.Waiting!.Email, waiting.Waiting.To));

        app.Services.AskNumber = (_, _, _, _) => Task.FromResult(new GivenNumber("INV-0042", NumberSource.Server));
        await app.Services.Signal.RunAsync();

        // No password is saved in tests, so the send is refused after the PDF and mail are made: it's final, and says why.
        var issued = app.Services.Documents.Get(waiting.Id)!;
        Assert.Equal(DocumentStatus.Issued, issued.Status);
        Assert.Null(issued.Delivery.Emailed);
        var note = Assert.Single(notes);
        Assert.Equal("INV-0042 is made final", note.Title);
        Assert.Contains("password", note.Text, StringComparison.Ordinal);
    });

    [Fact]
    public Task One_another_pc_set_waiting_is_left_to_that_pc() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var editor = Ready(app);
        await editor.IssueOnlyCommand.ExecuteAsync(null);
        var id = app.Services.Documents.List(DocumentKind.Invoice).Single().Id;
        app.Services.Documents.Change(id, s => s with { Waiting = s.Waiting! with { By = "OFFICE-PC" } });

        Assert.False(app.Services.Signal.Any());
        app.Services.AskNumber = (_, _, _, _) => Task.FromResult(new GivenNumber("INV-0042", NumberSource.Server));
        await app.Services.Signal.RunAsync();
        Assert.Equal(DocumentStatus.Draft, app.Services.Documents.Get(id)!.Status);
        var reopened = new DocumentEditorViewModel(app.Services.Documents.Get(id)!, app.Services, () => { });
        Assert.StartsWith("Waiting for signal on OFFICE-PC", reopened.WaitingLine, StringComparison.Ordinal);
    });
}
