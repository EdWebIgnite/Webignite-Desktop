using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Phone;
using Webignite.Core.Xero;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// One quote or invoice: where it stands, its lines and totals, and what's still owed. A draft can be changed or
/// deleted, and one emailed: made in Ignis, from this phone with its PDF; in Xero, by my PC, which is signed in there.
/// Payments stay on the PC.
/// </summary>
public sealed partial class DocumentViewModel(PhoneShell shell, string documentId) : PhonePage(shell)
{
    public StoredDocument? Stored { get; private set; }

    public override object? Shows => documentId;

    private Document? Doc => Stored?.Document;

    private bool IsQuote => Doc?.Kind == DocumentKind.Quote;

    public override string Title => Stored is null ? "Quote or invoice"
        : OwnInvoicing.NumberOf(Stored) is { Length: > 0 } number ? (IsQuote ? "Quote " : "Invoice ") + number
        : IsQuote ? "Draft quote" : "Draft invoice";

    public override string? Subtitle => Doc?.Customer.Name;

    public override bool IsMoney => true;

    public string Status { get; private set; } = "";
    public bool IsDone { get; private set; }
    public bool IsOverdue { get; private set; }

    /// <summary>"Dated 3 Nov 2026" and "Due 17 Nov 2026" (or "Expires" on a quote).</summary>
    public string Dates { get; private set; } = "";

    public string Reference => Doc?.Reference?.Trim() ?? "";
    public bool HasReference => Reference.Length > 0;

    public IReadOnlyList<LineRow> Lines { get; private set; } = [];

    /// <summary>Subtotal, discount and VAT, each only when there is one.</summary>
    public IReadOnlyList<TotalRow> Totals { get; private set; } = [];

    public string Total { get; private set; } = "";

    /// <summary>"R 1 200.00 still owed" on an invoice that isn't paid in full; empty otherwise.</summary>
    public string Owing { get; private set; } = "";

    public bool HasOwing => Owing.Length > 0;

    /// <summary>The customer is one of the clients, so their page is a tap away.</summary>
    public bool HasClient => client is not null;

    private Client? client;

    /// <summary>The last reading; the tests wait for it.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    private int reading;

    public override Task ShownAsync() => Reading = ReadAsync();

    // It and the clients are unlocked away from the thread that draws the screen.
    private async Task ReadAsync()
    {
        var mine = ++reading;
        var (found, clients) = await Task.Run(() => (Services.Store.Get(documentId), Services.Store.ListClients()));
        // A newer reading is on its way.
        if (mine != reading)
            return;
        Stored = found;
        if (Stored is not { } stored)
        {
            Say("This is no longer on the PC.", problem: true);
            OnPropertyChanged(string.Empty);
            return;
        }
        var doc = stored.Document;
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        Status = Receivables.StatusText(stored, today);
        IsDone = Receivables.IsDone(stored, today);
        IsOverdue = Receivables.IsOverdue(stored, today);
        var dates = new List<string>();
        if (doc.Date is { } date)
            dates.Add("Dated " + Day(date));
        if (doc.DueOrExpiryDate is { } due)
            dates.Add((IsQuote ? "Expires " : "Due ") + Day(due));
        Dates = string.Join(", ", dates);
        Lines = [.. doc.Lines.Select(l => new LineRow(l, doc.Currency))];
        var totals = new List<TotalRow>();
        if (doc.Subtotal is { } subtotal && subtotal != doc.Total)
            totals.Add(new("Subtotal", Money.Show(subtotal, doc.Currency)));
        // A discount typed as a percentage is on the document as that, not as an amount.
        if (doc.Discount() is var discount && discount != 0)
            totals.Add(new(DocumentDiscount.Label(doc), Money.Show(-discount, doc.Currency)));
        if (doc.TaxTotal is { } tax && tax != 0)
            totals.Add(new("VAT", Money.Show(tax, doc.Currency)));
        Totals = totals;
        Total = Money.Show(doc.Total ?? 0, doc.Currency);
        var outstanding = Receivables.Outstanding(stored);
        Owing = !IsQuote && outstanding > 0 && outstanding != (doc.Total ?? 0) ? Money.Show(outstanding, doc.Currency) + " still owed" : "";
        client = ClientDirectory.Find(clients, doc.Customer.Name);
        OnPropertyChanged(string.Empty);
    }

    // What can be done with it from here.

    private PhoneChange? Waiting => Services.Queue.Waiting().LastOrDefault(c => c.Target == documentId);

    /// <summary>"Your PC emails it once Ignis is open there." while what was asked is on its way.</summary>
    public string WaitingText => Waiting?.Kind switch
    {
        PhoneChangeKind.ToXero => "Your PC puts it in Xero once Ignis is open there.",
        PhoneChangeKind.EmailFromXero => "Your PC emails it once Ignis is open there.",
        _ => "",
    };

    public bool IsWaiting => WaitingText.Length > 0;

    private bool Own => Stored?.Own is not null || Services.Billing.Own;

    public bool CanChange => Stored is { } s && PhoneBilling.CanChange(s) && !IsWaiting;

    /// <summary>Made in Ignis: numbered here when it's still a draft, and mailed from this phone.</summary>
    private bool EmailsHere => Stored is { } s && Own && s.Own?.Voided is null && (s.Status == DocumentStatus.Issued || CanChange);

    /// <summary>In Xero, or on its way there: my PC sends it.</summary>
    private bool EmailsFromXero => Stored is { Settled: null } s && !Own && Services.CanChange && !IsWaiting
        && (CanChange || s.Xero.State == XeroWriteState.Verified && s.Document.Origin == DocumentOrigin.New);

    /// <summary>Its mail was sent from here a moment ago and is still on its way: Email isn't offered again meanwhile.</summary>
    public bool IsMailing => Shell.IsMailing(documentId);

    public bool CanEmail => (EmailsHere || EmailsFromXero) && !IsMailing;

    public string EmailText => Stored?.Delivery.Emailed is not null ? "Email it again" : IsQuote ? "Email the quote" : "Email the invoice";

    public bool CanGoToXero => CanChange && !Own && Services.CanChange;

    public bool HasPdf => Stored is not null && Own && Stored.Xero.Id is null;

    public bool CanInvoice => IsQuote && Stored?.Settled?.As is null or Settlement.Accepted && !CanChange;

    [ObservableProperty] public partial bool AskingToIssue { get; private set; }
    [ObservableProperty] public partial bool AskingWho { get; private set; }
    [ObservableProperty] public partial bool AskingToDelete { get; private set; }
    [ObservableProperty] public partial string To { get; set; } = "";
    [ObservableProperty] public partial string Cc { get; set; } = "";

    public string XeroNote => (IsQuote ? "Your PC emails it" : "Your PC approves it in Xero, so it counts as owed, and emails it")
        + " with its PDF, as soon as Ignis is open there.";

    [RelayCommand]
    private void Edit()
    {
        if (Stored is { } stored && CanChange)
            Shell.Go(new DocumentEditViewModel(Shell, stored, isNew: false));
    }

    [RelayCommand]
    private void MakeInvoice()
    {
        if (Stored is { } stored)
            Shell.Go(new DocumentEditViewModel(Shell, Services.Billing.Copy(stored, DocumentKind.Invoice), isNew: true));
    }

    [RelayCommand]
    private void Delete() => AskingToDelete = true;

    [RelayCommand]
    private void Leave() => AskingToDelete = AskingToIssue = AskingWho = false;

    [RelayCommand]
    private void ConfirmDelete()
    {
        AskingToDelete = false;
        if (Services.Billing.Delete(documentId) is not { } gone)
        {
            Say("It can't be deleted here any more: it was made final or put in Xero meanwhile.", problem: true);
            return;
        }
        Shell.Back();
        Shell.DocumentsChanged();
        Shell.Tell("Draft deleted.", actionText: "Undo", action: () =>
        {
            Services.Billing.PutBack(gone);
            Shell.DocumentsChanged();
            return Task.CompletedTask;
        });
    }

    [RelayCommand]
    private async Task Email()
    {
        if (Stored is not { } stored)
            return;
        Say("");
        if (DocumentValidator.Validate(stored.Document) is { Count: > 0 } problems && CanChange)
        {
            Say("It isn't ready to send. " + string.Join(" ", problems), problem: true);
            return;
        }
        if (!Own)
        {
            var (to, cc) = Services.Billing.AddressFor(stored);
            (To, Cc, AskingWho) = (to ?? "", cc ?? "", true);
            return;
        }
        if (Services.Billing.Mailbox is null)
        {
            Say("Put a mailbox on this phone first, in Mailboxes.", problem: true);
            return;
        }
        if (stored.Status != DocumentStatus.Issued)
            AskingToIssue = true;
        else
            await OpenMailAsync(stored);
    }

    /// <summary>Made final with its number, then its mail opens to look over and send.</summary>
    [RelayCommand]
    private async Task ConfirmIssue()
    {
        AskingToIssue = false;
        IsBusy = true;
        try
        {
            // The PC may have made it final or sent it since this phone last looked, so its copy is brought up to date
            // first; the number comes from the same server, so there is signal or it stops here anyway.
            await Services.SyncBusinessAsync();
            var (issued, problem) = await Task.Run(() => Services.Billing.IssueAsync(documentId));
            if (issued is null)
            {
                // Shown as it is now, which may be final and sent.
                await ShownAsync();
                Say(problem ?? "", problem: true);
                return;
            }
            Shell.DocumentsChanged();
            await OpenMailAsync(issued);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task OpenMailAsync(StoredDocument stored)
    {
        if (Services.Billing.Mailbox is not { } mailbox)
            return;
        var (name, data) = await Task.Run(() => Services.Billing.Pdf(stored));
        Shell.Go(ComposeViewModel.For(Shell, mailbox, Services.Billing.MailFor(stored, mailbox), stored.Id, files: [new PickedFile(name, data)]));
    }

    [RelayCommand]
    private void ConfirmWho()
    {
        var to = Core.Mail.Recipients.Parse(To);
        var cc = Core.Mail.Recipients.Parse(Cc);
        if (to.People.Count == 0 || to.Bad.Count + cc.Bad.Count > 0)
        {
            Say(to.People.Count == 0 && to.Bad.Count == 0 ? "Type who it goes to first." : "That isn't an email address: " + string.Join(", ", to.Bad.Concat(cc.Bad)) + ".", problem: true);
            return;
        }
        Say("");
        AskingWho = false;
        Ask(PhoneChangeKind.EmailFromXero, "Your PC emails it once Ignis is open there.", To.Trim(), Cc.Trim());
    }

    [RelayCommand]
    private void PutInXero()
    {
        if (Stored is { } stored && DocumentValidator.Validate(stored.Document) is { Count: > 0 } problems)
            Say("It isn't ready for Xero. " + string.Join(" ", problems), problem: true);
        else
            Ask(PhoneChangeKind.ToXero, "Your PC puts it in Xero once Ignis is open there.");
    }

    private void Ask(PhoneChangeKind kind, string said, string? to = null, string? cc = null) => Shell.Change(new PhoneChange
    {
        Id = PhoneChange.NewId(), At = Services.Clock.GetUtcNow(), Kind = kind, Target = documentId, Name = $"{Title} for {Subtitle}", To = to, Cc = cc,
    }, said);

    [RelayCommand]
    private async Task OpenPdf()
    {
        if (Stored is not { } stored)
            return;
        var (name, data) = await Task.Run(() => Services.Billing.Pdf(stored));
        try
        {
            await Services.Phone.OpenFileAsync(name, "application/pdf", data);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // No app on the phone shows PDFs.
            PhoneBackground.Note("Opening a PDF", e);
            Shell.Tell("Nothing on this phone opened the PDF. Save it and open it from Files.", problem: true);
        }
    }

    [RelayCommand]
    private async Task SavePdf()
    {
        if (Stored is not { } stored)
            return;
        var (name, data) = await Task.Run(() => Services.Billing.Pdf(stored));
        try
        {
            if (await Services.Phone.SaveFileAsync(name, data))
                Shell.Tell("Saved.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            PhoneBackground.Note("Saving a PDF", e);
            Shell.Tell($"{name} couldn't be saved.", problem: true);
        }
    }

    private static string Day(DateOnly day) => day.ToString("d MMM yyyy", CultureInfo.CurrentCulture);

    [RelayCommand]
    private void OpenClient()
    {
        if (client is not null)
            Shell.Go(new ClientViewModel(Shell, client.Id));
    }
}

/// <summary>One line: what it is, how many at what price, and its amount. A line with no price is a note.</summary>
public sealed record LineRow(Line Line, string? Currency)
{
    public string Description => Line.Description;

    public string Sum => Line is { Quantity: { } quantity, UnitPrice: { } price }
        ? quantity.ToString("0.####", CultureInfo.CurrentCulture) + " × " + Money.ShowPrice(price, Currency) : "";

    public bool IsPriced => Sum.Length > 0;

    public string Amount => IsPriced ? Money.Show(Line.Amount(), Currency) : "";
}

public sealed record TotalRow(string Label, string Amount);
