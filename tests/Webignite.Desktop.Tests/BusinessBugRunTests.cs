using Webignite.Core.Documents;
using Webignite.Core.Xero;
using Webignite.Desktop.ViewModels;
using Webignite.Services;

namespace Webignite.Desktop.Tests;

/// <summary>
/// Bugs on the business pages found in the bug run of 13 Dec 2026, each pinned by the case that showed it. Most come
/// from one trap: <c>Documents.Change</c> hands back the document as stored even when the change was turned away.
/// </summary>
public sealed class BusinessBugRunTests
{
    private static readonly GivenNumber NoSignal = new(null, NumberSource.NoSignal, NumberGiver.NoSignal);

    // A draft invoice made here, saved, with quotes and invoices made in Ignis.
    private static StoredDocument Draft(TestApp app, string price = "450")
    {
        app.Services.Settings.Documents = app.Services.Settings.Documents with { MakeInWebignite = true };
        var editor = new DocumentEditorViewModel(DocumentKind.Invoice, app.Services, () => { });
        editor.CustomerName = "Karoo Coffee Roasters";
        editor.Lines[0].Description = "Website hosting";
        editor.Lines[0].Price = price;
        editor.Keep();
        return app.Services.Documents.List(DocumentKind.Invoice).Single();
    }

    [Fact]
    public Task One_claude_prepared_waits_for_signal_and_is_numbered_like_any_other() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var draft = Draft(app);
        var prepared = app.Store.Save(draft with { Status = DocumentStatus.AwaitingApproval, Source = DocumentSource.Claude });
        app.Services.AskNumber = (_, _, _, _) => Task.FromResult(NoSignal);
        var editor = new DocumentEditorViewModel(prepared, app.Services, () => { });

        await editor.IssueOnlyCommand.ExecuteAsync(null);

        var waiting = app.Services.Documents.Get(prepared.Id)!;
        Assert.NotNull(waiting.Waiting);
        Assert.True(editor.IsWaiting);
        Assert.Equal(WaitingForSignal.Label, Receivables.StatusText(waiting, DateOnly.FromDateTime(DateTime.Today)));
        // Approved already: it isn't asked for again under To approve.
        Assert.Null(Approvals.Why(waiting, own: true));
        Assert.True(app.Services.Signal.Any());

        app.Services.AskNumber = (_, _, _, _) => Task.FromResult(new GivenNumber("INV-0042", NumberSource.Server));
        await app.Services.Signal.RunAsync();
        var issued = app.Services.Documents.Get(prepared.Id)!;
        Assert.Equal((DocumentStatus.Issued, "INV-0042"), (issued.Status, issued.Own!.Number));
    });

    [Fact]
    public Task A_payment_an_open_editor_records_after_the_invoice_was_paid_elsewhere_enters_no_money() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var draft = Draft(app, "1000");
        var editor = new DocumentEditorViewModel(draft, app.Services, () => { });
        await editor.IssueOnlyCommand.ExecuteAsync(null);
        var id = app.Services.Documents.List(DocumentKind.Invoice).Single().Id;
        await editor.StartPaymentCommand.ExecuteAsync(null);
        editor.PaymentAmountText = "1000";

        // Meanwhile it is paid in full from the bank statement (or the other PC), which this editor hasn't heard of.
        var today = DateOnly.FromDateTime(DateTime.Today);
        app.Services.Documents.Change(id, s => OwnInvoicing.Record(s, 1000m, today, "Bank", DateTimeOffset.Now));
        await editor.RecordPaymentCommand.ExecuteAsync(null);

        Assert.True(editor.XeroMessageIsProblem);
        Assert.Equal(1000m, OwnInvoicing.Paid(app.Services.Documents.Get(id)!));
        Assert.Empty(app.Store.ListEntries(DateOnly.MinValue, DateOnly.MaxValue));
        Assert.False(editor.CanRecordPayment);
    });

    [Fact]
    public Task The_queue_doesnt_mail_one_that_stopped_waiting_and_was_made_final_by_hand() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var notes = new List<string>();
        app.Services.ShowNote = (title, _, _) => notes.Add(title);
        var draft = Draft(app);
        app.Services.AskNumber = (_, _, _, _) => Task.FromResult(NoSignal);
        var editor = new DocumentEditorViewModel(draft, app.Services, () => { });
        await editor.IssueOnlyCommand.ExecuteAsync(null);
        app.Services.Documents.Change(draft.Id, s => s with { Waiting = s.Waiting! with { Email = true, To = "accounts@karoo.co.za" } });

        // While the queue asks the server for a number, the person stops waiting and makes it final by hand.
        app.Services.AskNumber = (_, _, _, _) =>
        {
            app.Services.Documents.Change(draft.Id, s => WaitingForSignal.Stop(s, DateTimeOffset.Now));
            app.Services.Documents.Change(draft.Id, s => OwnInvoicing.Issue(s, [s], DateTimeOffset.Now, given: "INV-0007"));
            return Task.FromResult(new GivenNumber("INV-0042", NumberSource.Server));
        };
        await app.Services.Signal.RunAsync();

        var issued = app.Services.Documents.Get(draft.Id)!;
        Assert.Equal("INV-0007", issued.Own!.Number);
        Assert.Null(issued.Delivery.Emailed);
        Assert.Empty(notes);
    });

    [Fact]
    public Task Start_over_keeps_what_changed_since_the_editor_opened() => Ui.Run(() =>
    {
        using var app = new TestApp(new HttpClientHandler());
        var draft = Draft(app);
        var unsure = app.Store.Save(draft with
        {
            Status = DocumentStatus.Draft,
            Xero = draft.Xero with { State = XeroWriteState.Uncertain, Problems = ["It isn't clear whether Xero got it."] },
        });
        var editor = new DocumentEditorViewModel(unsure, app.Services, () => { });

        // Changed on another page after this editor opened.
        app.Services.Documents.Change(unsure.Id, s => s with { Document = s.Document with { Reference = "PO 77" } });
        editor.StartOverCommand.Execute(null);

        var now = app.Services.Documents.Get(unsure.Id)!;
        Assert.Equal(XeroWriteState.None, now.Xero.State);
        Assert.Equal("PO 77", now.Document.Reference);
    });
}
