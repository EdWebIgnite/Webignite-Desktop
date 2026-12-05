using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Services;

namespace Webignite.Desktop.ViewModels;

// Quotes and invoices made final in Webignite itself, once that's switched on in Settings: Approve and email numbers
// it (carrying on from the numbers there already are) and opens the mail with Webignite's own PDF; payments are
// recorded here. Xero isn't written to for these.
public partial class DocumentEditorViewModel
{
    /// <summary>New quotes and invoices are made final here, not in Xero: always without Xero (<see cref="AppServices.OwnBilling"/>).</summary>
    public bool OwnMode => services.OwnBilling;

    /// <summary>Whether Xero is used: off, nothing to do with Xero shows.</summary>
    public bool UsesXero => services.UsesXero;

    /// <summary>Made final here: numbered, and no longer changed.</summary>
    public bool IsIssued => stored?.Status == DocumentStatus.Issued;

    /// <summary>Approve and email (or Email the quote) shows for a draft while quotes and invoices are made here.</summary>
    public bool ShowIssue => OwnMode && !IsIssued && XeroState == Webignite.Core.Xero.XeroWriteState.None;

    public string IssueButtonText => Kind == DocumentKind.Quote ? "Email the quote" : "Approve and email";

    public string IssueHint => !IsReady ? "Finish the document first."
        : Kind == DocumentKind.Quote
            ? $"It gets {NextNumberWords}, then the mail opens with the PDF attached. Nothing is sent until you press Send."
            : $"It gets {NextNumberWords} and counts as owed, then the mail opens with the PDF attached. Nothing is sent until you press Send.";

    private string NextNumberWords => NumbersShared
        ? $"the next {(Kind == DocumentKind.Quote ? "quote" : "invoice")} number from the sync server"
        : $"the next {(Kind == DocumentKind.Quote ? "quote" : "invoice")} number ({NextNumberShown})";

    private string NextNumberShown => CompanyBilling.NextNumber(Kind, services.Documents.List(Kind).Where(d => d.Id != stored?.Id), PickedCompany, documentSettings.NextNumberFor(Kind));

    public bool CanIssue => ShowIssue && IsReady && !XeroBusy;

    public string NumberPlaceholder => NumberLocked ? "Given when it's made final" : OwnMode ? "Next number" : "Xero's next";

    /// <summary>Signed in to sync, the sync server gives the number when it's made final, so every PC counts in one list.</summary>
    public bool NumbersShared => OwnMode && services.Numbers.Shared;

    /// <summary>The number can't be typed: the sync server gives it when the draft is made final.</summary>
    public bool NumberLocked => NumbersShared && !IsIssued;

    public string NumberTip => NumberLocked
        ? "The sync server gives it the next number when you approve or email it, so no other PC can use the same one."
        : "Leave empty for the next number, or type your own, e.g. WEB-2026-014";

    private const string SharedNumberNote = "It gets the next number from the sync server when you approve or email it, so no other PC can use the same one.";

    [ObservableProperty]
    public partial string PaymentNote { get; set; } = "";

    /// <summary>Makes it final here and opens the mail with Webignite's own PDF.</summary>
    [RelayCommand]
    private Task Issue() => IssueThen(email: true);

    /// <summary>Makes it final here without mailing it, e.g. when it went another way.</summary>
    [RelayCommand]
    private Task IssueOnly() => IssueThen(email: false);

    private async Task IssueThen(bool email)
    {
        if (!CanIssue)
        {
            // Opened from the list's right-click menu on a draft that isn't finished: say why nothing happened.
            if (ShowIssue && !IsReady)
                ShowXero("It can't be made final yet. " + IssueHint, problem: true);
            return;
        }
        if (ClientToCheck() is { } check)
        {
            ShowXero(check, problem: true);
            return;
        }
        Save();
        if (stored is null)
            return;
        var id = stored.Id;
        // Signed in to sync, the number comes from the server, so no other PC can give it too.
        XeroBusy = true;
        GivenNumber given;
        try
        {
            given = await services.Numbers.AskAsync(SharedNumbers.ListOf(Kind), PickedCompany?.Id, NextNumberShown, id);
        }
        finally
        {
            XeroBusy = false;
        }
        if (!given.NumberHere && given.Number is null)
        {
            ShowXero(given.Problem ?? NumberGiver.NoSignal, problem: true);
            return;
        }
        var all = services.Documents.List(Kind);
        var issued = services.Documents.Change(id, s => CompanyBilling.Issue(WithDeposits(s), all, DateTimeOffset.Now, PickedCompany, documentSettings.NextNumberFor(Kind),
            documentSettings.QuoteExpiryDays, given.Number));
        if (issued is not { Status: DocumentStatus.Issued })
        {
            ShowXero("It couldn't be made final: it may have gone to Xero from another page meanwhile.", problem: true);
            return;
        }
        stored = issued;
        // Its quote, made here too, is now invoiced.
        if (issued.FromQuote is { } quoteId)
            services.Documents.Change(quoteId, q => OwnInvoicing.MarkInvoiced(q, DateTimeOffset.Now));
        NumberText = issued.Own!.Number;
        ShowDates(issued.Document);
        DueText = issued.Document.DueOrExpiryDate?.ToString("d MMM yyyy") ?? "";
        changed = false;
        AfterOwnChange();
        if (!email)
        {
            ShowXero($"{issued.Own.Number} is made final. Email it when you're ready.", problem: false);
            return;
        }
        await PrepareOwnEmail();
    }

    /// <summary>The mail with Webignite's own PDF of it, from the invoice mailbox. It goes only when Send is pressed.</summary>
    private async Task PrepareOwnEmail()
    {
        if (stored is null)
            return;
        stored = services.Documents.Get(stored.Id) ?? stored;
        if (services.Drafts.InvoiceMailboxFor(CompanyIdNow) is not { } mailbox)
        {
            ShowXero(MailDrafts.NoInvoiceMailbox, problem: true);
            return;
        }
        XeroBusy = true;
        try
        {
            var client = services.Clients.Find(stored.Document.Customer.Name);
            var brand = services.Settings.BrandFor(CompanyIdNow);
            var sheet = DocumentSheets.Build(stored, brand, client, services.CompanyOf(stored.Document.CompanyId)?.VatNumber);
            var bytes = await Task.Run(() => Webignite.Tools.DocumentPdfMaker.Make(sheet));
            var pdf = await services.Drafts.AttachAsync(sheet.FileName, bytes);
            var values = new DocumentEmailValues
            {
                Currency = stored.Document.Currency,
                Kind = Kind,
                ContactName = client?.Called ?? stored.Document.Customer.Name,
                FirstName = FirstName(client?.ContactPerson),
                Number = OwnInvoicing.NumberOf(stored) ?? "",
                Total = stored.Document.Total ?? 0,
                AmountDue = Kind == DocumentKind.Invoice ? OwnInvoicing.Due(stored) : null,
                DueOrExpiryDate = stored.Document.DueOrExpiryDate,
                Reference = stored.Document.Reference,
                OnlineLink = sheet.PayLink,
                TradingName = string.IsNullOrWhiteSpace(brand.CompanyName) ? "Webignite" : brand.CompanyName.Trim(),
            };
            var filled = DocumentEmail.Fill(services.Settings.EmailTemplates.For(Kind), values);
            var id = stored.Id;
            var opened = services.Drafts.Open(new MailDraft(mailbox,
                services.Contacts.AddressFor(stored.Document.Customer.Name, Kind == DocumentKind.Quote ? MailFor.Quotes : MailFor.Invoices) ?? ClientMail.First(client?.Email) ?? stored.Document.Customer.Email,
                filled.Subject, filled.Body)
            {
                Attachments = [pdf],
                NoAddress = $"No email address is saved for {values.ContactName}. Type it in To.",
                Unfilled = filled.Unfilled,
                AfterSent = sentTo =>
                {
                    var now = DateTimeOffset.Now;
                    stored = services.Documents.Change(id, s => s with
                    {
                        Delivery = s.Delivery with
                        {
                            Approved = s.Delivery.Approved ?? now,
                            Emailed = now,
                            EmailedTo = sentTo is { Count: > 0 } ? Recipients.Short(sentTo) : s.Delivery.EmailedTo,
                        },
                    }) ?? stored;
                    AfterOwnChange();
                    return Task.CompletedTask;
                },
                Note = BrandedNote,
                Layout = () => DocumentMailLayout.Build(values, brand, AcceptTo(mailbox)),
            });
            ShowXero(opened ? "" : MailDrafts.AnotherOpen, problem: !opened);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Webignite.Data.AppLog.Write("Getting a quote or invoice made here ready to email", e);
            ShowXero("Couldn't get it ready: " + e.Message, problem: true);
        }
        finally
        {
            XeroBusy = false;
            AfterOwnChange();
        }
    }

    private static string? FirstName(string? person) =>
        string.IsNullOrWhiteSpace(person) ? null : person.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];

    private void RecordOwnPayment(decimal? amount, DateOnly? day)
    {
        if (stored is null)
            return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        // Paid more than owed: with the box ticked, the rest is held as credit for the client rather than refused.
        var over = 0m;
        if (KeepExtraAsCredit && amount is { } typed && day is { } paidOn)
            (amount, over) = ClientCredit.Split(stored, typed, paidOn);
        if (OwnInvoicing.Check(stored, amount, day, today) is { } problem)
        {
            ShowXero(problem + (problem.StartsWith("That's more than", StringComparison.Ordinal) ? " Tick Keep the extra as credit to hold the rest for the client." : ""), problem: true);
            return;
        }
        var note = PaymentNote;
        var recorded = services.Documents.Change(stored.Id, s => OwnInvoicing.Record(s, amount!.Value, day!.Value, note, DateTimeOffset.Now));
        if (recorded is null || OwnInvoicing.Paid(recorded) == OwnInvoicing.Paid(stored))
        {
            ShowXero("It couldn't be recorded: it may have been paid off from another page meanwhile.", problem: true);
            return;
        }
        stored = recorded;
        RecordingPayment = false;
        // It shows under Money received too, so the month's figures follow without typing it again.
        services.Store.SaveEntry(new Webignite.Core.Finance.MoneyEntry
        {
            Id = Webignite.Core.Finance.MoneyEntry.NewId(),
            Kind = Webignite.Core.Finance.EntryKind.Received,
            Date = day!.Value,
            Amount = Money.Cents(amount!.Value),
            Party = recorded.Document.Customer.Name,
            Note = recorded.Own!.Number + (string.IsNullOrWhiteSpace(note) ? "" : ", " + note.Trim()),
            DocumentId = recorded.Id,
            CompanyId = recorded.Document.CompanyId,
            Created = DateTimeOffset.Now,
        });
        if (over > 0)
        {
            services.Documents.KeepCredit(recorded.Document.Customer.Name, over, day!.Value, recorded.Document.CompanyId,
                $"Paid more than {recorded.Own!.Number} owed", DateTimeOffset.Now);
            ShowXero($"{Shown(amount!.Value)} recorded, and {Shown(over)} more held as credit for {recorded.Document.Customer.Name}. {recorded.Own!.Number} is paid.", problem: false);
            AfterOwnChange();
            return;
        }
        ShowXero(recorded.Settled?.As == Settlement.Paid
            ? $"{Shown(amount!.Value)} recorded. {recorded.Own!.Number} is paid."
            : $"{Shown(amount!.Value)} recorded. {Shown(OwnInvoicing.Due(recorded))} is still owed.", problem: false);
        AfterOwnChange();
    }

    // A change to one made here, applied to it as stored now; says what happened, or that it had moved on meanwhile.
    private void OwnChange(Func<StoredDocument, StoredDocument?> change, Func<StoredDocument, string> said)
    {
        if (stored is null)
            return;
        StoredDocument? made = null;
        var saved = services.Documents.Change(stored.Id, s => made = change(s));
        if (made is null || saved is null)
        {
            ShowXero("It couldn't be done: it changed on another page meanwhile.", problem: true);
            AfterOwnChange();
            return;
        }
        stored = saved;
        ShowXero(said(saved), problem: false);
        AfterOwnChange();
    }

    private void AfterOwnChange()
    {
        RefreshXero();
        RefreshEmail();
        foreach (var name in new[] { nameof(IsIssued), nameof(NumberLocked), nameof(NumberPlaceholder), nameof(NumberTip), nameof(ShowIssue), nameof(CanBillDeposit), nameof(DepositsNote), nameof(HasDepositsNote), nameof(CanIssue), nameof(IssueHint), nameof(Title), nameof(NumberNote),
            nameof(CanRecordPayment), nameof(PaymentHint), nameof(PaymentTitle), nameof(IsEditable), nameof(CanType), nameof(CanPickDates), nameof(ShowCreate),
            nameof(CanVoid), nameof(VoidLabel), nameof(VoidYes), nameof(VoidQuestion), nameof(CanCredit), nameof(CreditHint), nameof(CreditButtonText), nameof(CreditTitle), nameof(CreditStartText), nameof(CreditNotesText),
            nameof(CreditNoteRows), nameof(HasCreditNotes), nameof(CanDecideQuote) })
            OnPropertyChanged(name);
    }
}
