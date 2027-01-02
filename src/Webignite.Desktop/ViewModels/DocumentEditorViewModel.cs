using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;
using Webignite.Core.Xero;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Writes a quote or invoice by hand. Totals, dates and checks come from Webignite.Core, the same
/// rules the assistants' documents go through, so what you see here is what Xero will get.
/// </summary>
public partial class DocumentEditorViewModel : ViewModelBase
{
    private readonly AppServices services;
    private readonly Action close;
    private StoredDocument? stored;

    /// <summary>Which one is open, for the back arrow (<see cref="IHasSpot"/>); one not saved yet has nothing to come back to.</summary>
    internal string Spot => stored?.Id ?? "new";

    private bool loading;
    private bool changed; // typed into since it was opened or last saved
    private readonly DocumentSettings documentSettings; // read once: Build runs on every key

    public DocumentEditorViewModel(DocumentKind kind, AppServices services, Action close)
    {
        Kind = kind;
        this.services = services;
        this.close = close;
        documentSettings = services.Settings.Documents;
        DepositPercentText = documentSettings.DepositPercent.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture);
        Lines.CollectionChanged += (_, _) => MarkFirstLine();
        LoadFields(new Document { Kind = kind, Origin = DocumentOrigin.New, Customer = new Customer { Name = "" }, Lines = [] });
        loading = true;
        ShowCompany(null);
        loading = false;
        Lines.Add(NewRow());
        Recalculate();
        changed = false;
    }

    public DocumentEditorViewModel(StoredDocument stored, AppServices services, Action close)
        : this(stored.Document.Kind, services, close)
    {
        this.stored = stored;
        Load(stored.Document);
    }

    /// <summary>Fills the boxes from a document, e.g. when it opens or a change is put aside.</summary>
    private void Load(Document doc)
    {
        loading = true;
        opened = doc.Customer;
        CustomerName = doc.Customer.Name;
        Reference = doc.Reference ?? "";
        Notes = doc.Notes ?? "";
        // The sync server gives every number, so one typed on a draft wouldn't be used.
        NumberText = NumberLocked ? "" : doc.Number ?? "";
        DiscountText = DocumentDiscount.Show(doc);
        ShowCompany(doc.CompanyId);
        LoadFields(doc);
        ShowDates(doc);
        dueFollows = false;
        Lines.Clear();
        foreach (var line in doc.Lines)
            Lines.Add(LineRowViewModel.From(line, Recalculate));
        if (Lines.Count == 0)
            Lines.Add(NewRow());
        loading = false;
        Recalculate();
        changed = false;
    }

    public DocumentKind Kind { get; }
    public string Title => IsWaiting ? (Kind == DocumentKind.Quote ? "Quote waiting for signal" : "Invoice waiting for signal")
        : (stored is null ? null : OwnInvoicing.NumberOf(stored)) ?? (stored is null ? (Kind == DocumentKind.Quote ? "New quote" : "New invoice") : (Kind == DocumentKind.Quote ? "Draft quote" : "Draft invoice"));
    public string DueLabel => Kind == DocumentKind.Quote ? "Expires" : "Due";
    public string NumberNote =>
        IsWaiting ? "It gets its number from the sync server once there's signal, so no other PC can use the same one."
        : stored?.Document.Origin == DocumentOrigin.Xero
            ? UsesXero ? "Made in Xero and brought in here. Change it in Xero; it updates here every few hours." : "Made in Xero and brought in here before Xero was switched off."
        : stored is { Status: DocumentStatus.Issued, Own: { } taken, FromXero: not null } ? $"Taken over from Xero, where it was {taken.Number}. Payments, reminders, voids and credit notes happen here now."
        : stored is { FromXero: not null, Own: null } && OwnMode ? (NumbersShared ? $"A draft taken over from Xero. {SharedNumberNote}"
            : stored.Document.Number is { Length: > 0 } kept
            ? $"A draft taken over from Xero. It keeps {kept} when you approve or email it."
            : "A draft taken over from Xero. It gets the next number when you approve or email it.")
        : stored is { Status: DocumentStatus.Issued, Own: { } own } ? $"Made final in Ignis on {own.Issued.ToLocalTime():d MMM yyyy}, so it can't be changed. Make a copy to start a new one."
        : OwnMode && stored?.Xero.Number is null ? (NumbersShared ? SharedNumberNote : "It gets the next number when you approve or email it.")
        : stored is { Xero.State: XeroWriteState.Editing, ChangedByAssistant: not null }
            ? $"{(stored.Source == DocumentSource.ChatGpt ? "ChatGPT" : "Claude")} changed draft {stored.Xero.Number}; Xero still has the old copy. Check it, then Update draft in Xero puts the change in, or Discard changes keeps Xero's."
        : stored?.Xero.State == XeroWriteState.Editing ? $"Changing draft {stored.Xero.Number} here. Update draft in Xero puts the change in."
        : stored is not null && XeroEdits.CanChange(stored) ? "A draft in Xero. Change this draft to edit it here and update Xero."
        : stored?.Xero.Number is not null ? (UsesXero ? "Created in Xero. Changes are made in Xero from here on." : "Created in Xero before Xero was switched off.")
        : stored is { Status: DocumentStatus.AwaitingApproval } ? $"{(stored.Source == DocumentSource.ChatGpt ? "ChatGPT" : "Claude")} prepared this. Check it, change anything, then create it in Xero."
        : NumberText.Trim().Length > 0 ? $"It goes into Xero as {NumberText.Trim()}."
        : "Xero gives it the next number when it is created.";

    public ObservableCollection<LineRowViewModel> Lines { get; } = [];
    public ObservableCollection<string> Problems { get; } = [];

    [ObservableProperty]
    public partial string CustomerName { get; set; } = "";

    [ObservableProperty]
    public partial string Reference { get; set; } = "";

    [ObservableProperty]
    public partial string Notes { get; set; } = "";

    /// <summary>The number it goes into Xero with; empty lets Xero give the next one.</summary>
    [ObservableProperty]
    public partial string NumberText { get; set; } = "";

    /// <summary>The discount on the whole document as typed: "10%" or an amount in Rand.</summary>
    [ObservableProperty]
    public partial string DiscountText { get; set; } = "";

    /// <summary>The discount taken off, as Rand, for the totals; empty when there's none.</summary>
    [ObservableProperty]
    public partial string DiscountShown { get; set; } = "";

    [ObservableProperty]
    public partial string DiscountLabel { get; set; } = "Discount";

    public bool HasDiscount => DiscountShown.Length > 0;

    partial void OnDiscountShownChanged(string value) => OnPropertyChanged(nameof(HasDiscount));

    partial void OnNumberTextChanged(string value)
    {
        OnPropertyChanged(nameof(NumberNote));
        Recalculate();
    }

    partial void OnDiscountTextChanged(string value) => Recalculate();

    [ObservableProperty]
    public partial string Subtotal { get; set; } = "";

    [ObservableProperty]
    public partial string Total { get; set; } = "";

    [ObservableProperty]
    public partial string DateText { get; set; } = "";

    [ObservableProperty]
    public partial string DueText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsReady { get; set; }

    [ObservableProperty]
    public partial string SaveState { get; set; } = "";

    partial void OnCustomerNameChanged(string value)
    {
        OfferProjects();
        CustomerChanged();
        Recalculate();
    }

    partial void OnReferenceChanged(string value) => Recalculate();

    partial void OnNotesChanged(string value) => Recalculate();

    [RelayCommand]
    private void AddLine()
    {
        Lines.Add(NewRow());
        Recalculate();
    }

    /// <summary>Puts an amount from the calculator on the first empty line, or a new one. False when it can't be changed.</summary>
    public bool AddAmount(decimal amount, string description)
    {
        if (!IsEditable)
            return false;
        var row = Lines.FirstOrDefault(r => r.IsBlank);
        if (row is null)
        {
            row = NewRow();
            Lines.Add(row);
        }
        row.Description = description;
        row.Quantity = "1";
        row.Price = Webignite.Core.Tools.Calculator.Plain(Money.Cents(amount));
        Recalculate();
        return true;
    }

    [RelayCommand]
    private void RemoveLine(LineRowViewModel row)
    {
        Lines.Remove(row);
        if (Lines.Count == 0)
            Lines.Add(NewRow());
        Recalculate();
    }

    public bool IsQuote => Kind == DocumentKind.Quote;

    /// <summary>Copy and Make invoice need something to copy.</summary>
    public bool CanCopy => HasContent;

    /// <summary>Starts a new draft of the same kind with this one's customer, lines and notes.</summary>
    [RelayCommand]
    private void Copy() => OpenCopy(Kind);

    /// <summary>Starts a draft invoice from this quote, for when the client says yes.</summary>
    [RelayCommand]
    private void MakeInvoice() => OpenCopy(DocumentKind.Invoice);

    private void OpenCopy(DocumentKind kind)
    {
        if (!HasContent)
            return;
        if (IsEditable && (changed || stored is null))
            Save();
        var source = stored ?? new StoredDocument { Id = StoredDocument.NewId(), Document = Build() };
        var copy = services.Documents.Copy(source, kind, services.Settings.Documents, DateOnly.FromDateTime(DateTime.Today));
        services.Go.Document(copy);
    }

    /// <summary>Saves to this PC. Works even when the document isn't finished yet.</summary>
    [RelayCommand]
    private void Save()
    {
        if (!IsEditable)
            return; // Once it has gone to Xero, Xero holds the real copy.
        // Saved onto the document as it is now, and only while it still hasn't gone to Xero. An editor left open
        // on another page mustn't wipe a Xero link made from here meanwhile, or the next Create makes a second one.
        var latest = services.Documents.SaveDraft(stored?.Id ?? StoredDocument.NewId(), Build());
        if (latest is { Xero.State: not (XeroWriteState.None or XeroWriteState.Editing) })
        {
            stored = latest;
            RefreshXero();
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(NumberNote));
            SaveState = "Not saved: it went to Xero from another page while this was open, so Xero holds it now.";
            return;
        }
        if (latest.Status == DocumentStatus.Issued)
        {
            // Made final from another page or the other PC while this was open: what was typed here isn't kept.
            stored = latest;
            AfterOwnChange();
            SaveState = "Not saved: it was made final from another page or PC while this was open, so it can't be changed now.";
            return;
        }
        stored = latest;
        OnPropertyChanged(nameof(CanDelete));
        changed = false;
        SaveState = $"Saved {stored.Updated.ToLocalTime():HH:mm}";
        SavedStamp++;
        OnPropertyChanged(nameof(Title));
    }

    /// <summary>
    /// Opens the quote or invoice as Webignite prints it itself, in the PDF tools: what was typed is saved first, and
    /// nothing goes to Xero or the client.
    /// </summary>
    [RelayCommand]
    private async Task SeePdf()
    {
        Keep();
        if (stored is null || (services.Documents.Get(stored.Id) ?? stored) is not { } current)
        {
            SaveState = "Add a customer or a line first.";
            return;
        }
        var sheet = services.SheetOf(current with { Document = current.Document with { CompanyId = CompanyIdNow } });
        try
        {
            var pdf = await Task.Run(() => Webignite.Tools.DocumentPdfMaker.Make(sheet));
            services.Go.Pdf(sheet.FileName, pdf);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Webignite.Data.AppLog.Write("Making a quote or invoice PDF", e);
            SaveState = "Couldn't make the PDF: " + e.Message;
        }
    }

    /// <summary>Opens the tool that lays out quotes and invoices, on this kind.</summary>
    [RelayCommand]
    private void ChangeDesign() => services.Go.Design(Kind);

    /// <summary>
    /// Saves what was typed before the editor goes away for any reason: another document opened over it, another
    /// client picked, or the app closing. Back already saves; this covers every other way out.
    /// </summary>
    public void Keep()
    {
        StopSaveTimer();
        if (!deleted && changed && HasContent)
            Save();
    }

    // Deleted from this editor: closing must not save it back.
    private bool deleted;

    /// <summary>Set by the list the editor is open in: deletes the document there and offers Undo.</summary>
    public Action<string>? DeleteIt { get; set; }

    /// <summary>A saved quote or invoice that has never been in Xero can be deleted here, made final or not.</summary>
    public string DeleteTip => stored is null ? "" : Approvals.DeleteTip(services.Documents.Get(stored.Id) ?? stored, UsesXero);

    public bool CanDelete => DeleteIt is not null && stored is not null && Approvals.CanDeleteHere(services.Documents.Get(stored.Id) ?? stored);

    [RelayCommand]
    private void Delete()
    {
        if (stored is null || DeleteIt is null)
            return;
        deleted = true;
        close();
        DeleteIt(stored.Id);
    }

    /// <summary>Counts up on each save, so the short "Saved" note beside the Save button shows again.</summary>
    [ObservableProperty]
    public partial int SavedStamp { get; set; }

    [RelayCommand]
    private void Back()
    {
        StopSaveTimer();
        // Only what was typed is saved: an unchanged copy saved back would undo a change Claude or ChatGPT made meanwhile.
        if ((changed || stored is null) && HasContent && !deleted)
            Save();
        close();
    }

    private bool HasContent => !string.IsNullOrWhiteSpace(CustomerName) || Lines.Any(row => !row.IsBlank) || stored is not null;

    public Document Build()
    {
        var discount = DocumentDiscount.Read(DiscountText);
        var company = PickedCompany;
        var doc = DocumentDefaults.Complete(DocumentDefaults.TakenInHand(new Document
        {
            Kind = Kind,
            Number = string.IsNullOrWhiteSpace(NumberText) ? null : NumberText.Trim(),
            DocumentDiscountPercent = discount.Percent,
            DocumentDiscountAmount = discount.Amount,
            Origin = stored?.Document.Origin ?? DocumentOrigin.New,
            // Only the name is edited here. The email and address an assistant or import supplied stay with their own
            // customer (Customer.Named). Against the one it opened with, not the last save, as every letter typed is saved.
            Customer = VatRules.Stamp((opened ?? new Customer { Name = "" }).Named(CustomerName, ClientNamed(CustomerName.Trim())), ClientNamed(CustomerName.Trim())),
            Reference = string.IsNullOrWhiteSpace(Reference) ? null : Reference.Trim(),
            Notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim(),
            Date = Day(DateValue) ?? stored?.Document.Date,
            DueOrExpiryDate = Day(DueValue) ?? stored?.Document.DueOrExpiryDate,
            Lines = Lines.Select(row => row.ToLine()).OfType<Line>().ToList(),
            Fields = TypedFields(),
            CompanyId = stored?.Document.CompanyId,
            // Set by an assistant, a copy or a spreadsheet and not shown here: kept.
            Terms = stored?.Document.Terms,
            Currency = stored?.Document.Currency,
        }), documentSettings, DateOnly.FromDateTime(DateTime.Today), company);
        // One read from Xero keeps its figures; it still says which company it is from.
        return company is not null && doc.CompanyId != company.Id ? doc with { CompanyId = company.Id } : doc;
    }

    // The customer as the document had it when it was loaded.
    private Customer? opened;

    private (string Name, Webignite.Core.Clients.Client? Client)? clientNamed;

    /// <summary>The client by this name, looked up again only when the name changes, as the totals are worked out on every key.</summary>
    private Webignite.Core.Clients.Client? ClientNamed(string name)
    {
        if (clientNamed is not { } known || known.Name != name)
            clientNamed = known = (name, name.Length == 0 ? null : services.Clients.Find(name));
        return known.Client;
    }

    private LineRowViewModel NewRow() => new(Recalculate);

    private void Recalculate()
    {
        if (loading)
            return;
        changed = true;
        // Once it can't be changed it shows its own figures, not what today's settings would make of it.
        var doc = !IsEditable && stored is { } final ? final.Document : Build();
        foreach (var row in Lines)
            row.Currency = doc.Currency;
        if (DateValue is null && doc.Date is not null)
            ShowDates(doc);
        Subtotal = Money.Show(doc.Subtotal ?? doc.LinesTotal(), doc.Currency);
        DiscountShown = doc.Discount() is > 0 and var off ? "− " + Money.Show(off, doc.Currency) : "";
        DiscountLabel = DocumentDiscount.Label(doc);
        Vat = doc.VatRate is not null || doc.TaxTotal is > 0 ? Money.Show(doc.TaxTotal ?? 0, doc.Currency) : "";
        VatLabel = doc.VatRate is { } rate ? $"VAT {rate:0.##}%" : "VAT";
        Total = Money.Show(doc.Total ?? Money.Cents(doc.NetSubtotal() + (doc.TaxTotal ?? 0)), doc.Currency);
        DateText = doc.Date?.ToString("d MMM yyyy") ?? "";
        DueText = doc.DueOrExpiryDate?.ToString("d MMM yyyy") ?? "";
        if (!SaveState.StartsWith("Saved ", StringComparison.Ordinal))
            SaveState = "";
        SaveSoon();

        OnPropertyChanged(nameof(CanCopy));
        Problems.Clear();
        if (DocumentDiscount.Read(DiscountText).Problem is { } discountProblem)
            Problems.Add(discountProblem);
        foreach (var problem in DocumentValidator.Validate(doc))
            Problems.Add(problem);
        IsReady = Problems.Count == 0;
        OnPropertyChanged(nameof(CanIssue));
        OnPropertyChanged(nameof(IssueHint));
    }
}
