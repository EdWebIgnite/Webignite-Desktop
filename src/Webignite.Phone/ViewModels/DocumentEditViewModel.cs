using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.People;
using Webignite.Core.Tools;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// Making a quote or invoice, or changing a draft: who it's for, its lines (typed, or from the price list), the due or
/// expiry date, a reference and notes, with the total worked out as it's typed. Saved, it is a draft on every PC too.
/// </summary>
public sealed partial class DocumentEditViewModel : PhonePage
{
    private readonly StoredDocument start;
    private readonly bool isNew;
    private bool ready;
    private bool changed;
    private bool kept;
    private bool settingClient;

    public DocumentEditViewModel(PhoneShell shell, StoredDocument start, bool isNew) : base(shell)
    {
        this.start = start;
        this.isNew = isNew;
        var doc = start.Document;
        ClientName = doc.Customer.Name;
        Reference = doc.Reference ?? "";
        Notes = doc.Notes ?? "";
        Companies = Services.Billing.Companies;
        PickedCompany = Services.Billing.CompanyOf(doc.CompanyId);
        PriceChoices = [.. Services.Billing.PriceList.Select(e => new PriceChoice(e))];
        foreach (var line in doc.Lines)
            Lines.Add(new LineEdit(line, Changed));
        if (Lines.Count == 0)
            Lines.Add(new LineEdit(null, Changed));
        // What it opened with is no change, also when the company it names is no longer set up.
        company = PickedCompany;
        // Worked out as the PC does, from the days set there, until another is picked.
        Due = (doc.DueOrExpiryDate ?? Build().DueOrExpiryDate) is { } due ? new DateTimeOffset(due.ToDateTime(TimeOnly.MinValue)) : null;
        ready = true;
        Show();
    }

    public static DocumentEditViewModel New(PhoneShell shell, DocumentKind kind, string? client = null)
    {
        ArgumentNullException.ThrowIfNull(shell);
        var billing = shell.Services.Billing;
        // From the company this client's others are from, or the only one there is.
        var company = CompanyBilling.ForCustomer(shell.Services.Store.List(), client) ?? (billing.Companies is [{ } only] ? only.Id : null);
        return new(shell, new StoredDocument
        {
            Id = StoredDocument.NewId(),
            Document = new Document { Kind = kind, Origin = DocumentOrigin.New, Customer = new Customer { Name = client ?? "" }, Lines = [], CompanyId = company },
        }, isNew: true);
    }

    private DocumentKind Kind => start.Document.Kind;

    private bool IsQuote => Kind == DocumentKind.Quote;

    public override string Title => (isNew ? "New " : "Change the ") + (IsQuote ? "quote" : "invoice");

    public override bool IsMoney => true;

    public override object? Shows => isNew ? (Kind, start.FromQuote) : start.Id;

    [ObservableProperty] public partial string ClientName { get; set; }

    /// <summary>Clients matching what's typed, a tap away.</summary>
    public ObservableCollection<string> Suggestions { get; } = [];

    public bool HasSuggestions => Suggestions.Count > 0;

    public ObservableCollection<LineEdit> Lines { get; } = [];

    public IReadOnlyList<Company> Companies { get; }

    public bool PicksCompany => Companies.Count > 1;

    [ObservableProperty] public partial Company? PickedCompany { get; set; }

    [ObservableProperty] public partial DateTimeOffset? Due { get; set; }

    public string DueLabel => IsQuote ? "Valid until" : "Due";

    [ObservableProperty] public partial string Reference { get; set; }

    [ObservableProperty] public partial string Notes { get; set; }

    public IReadOnlyList<PriceChoice> PriceChoices { get; }

    public bool HasPriceList => PriceChoices.Count > 0;

    [ObservableProperty] public partial bool ShowsPriceList { get; private set; }

    public string Total { get; private set; } = "";

    /// <summary>"Includes VAT of R 150.00" or the discount taken off; empty when there's neither.</summary>
    public string TotalNote { get; private set; } = "";

    public bool HasTotalNote => TotalNote.Length > 0;

    /// <summary>Back was tapped with something typed: it asks first.</summary>
    [ObservableProperty] public partial bool AskingToLeave { get; private set; }

    partial void OnClientNameChanged(string value)
    {
        Changed();
        if (settingClient || !ready)
            return;
        Suggestions.Clear();
        if (value.Trim().Length > 0)
            foreach (var client in Services.Store.ListClients().Where(c => ClientDirectory.MatchesWords(c, value) && c.Name != value.Trim())
                         .OrderBy(c => c.Called, StringComparer.CurrentCultureIgnoreCase).Take(5))
                Suggestions.Add(client.Name);
        OnPropertyChanged(nameof(HasSuggestions));
    }

    partial void OnPickedCompanyChanged(Company? value) => Changed();
    partial void OnDueChanged(DateTimeOffset? value) => Changed();
    partial void OnReferenceChanged(string value) => Changed();
    partial void OnNotesChanged(string value) => Changed();

    [RelayCommand]
    private void PickClient(string name)
    {
        settingClient = true;
        ClientName = name;
        settingClient = false;
        Suggestions.Clear();
        OnPropertyChanged(nameof(HasSuggestions));
        if (PicksCompany && CompanyBilling.ForCustomer(Services.Store.List(), name) is { } theirs)
            PickedCompany = Companies.FirstOrDefault(c => c.Id == theirs) ?? PickedCompany;
    }

    [RelayCommand]
    private void AddLine()
    {
        var line = new LineEdit(null, Changed);
        line.ShowIn(currency);
        Lines.Add(line);
    }

    [RelayCommand]
    private void RemoveLine(LineEdit line)
    {
        Lines.Remove(line);
        if (Lines.Count == 0)
            AddLine();
        Changed();
    }

    [RelayCommand]
    private void TogglePriceList() => ShowsPriceList = !ShowsPriceList;

    [RelayCommand]
    private void AddPrice(PriceChoice choice)
    {
        var lines = PriceList.AddTo(Lines.Select(l => l.ToLine()), choice.Entry);
        Lines.Clear();
        foreach (var line in lines)
            Lines.Add(new LineEdit(line, Changed));
        ShowsPriceList = false;
        Changed();
    }

    private void Changed()
    {
        if (!ready)
            return;
        changed = true;
        Show();
    }

    // The company picked when it opened: only another one picked since changes whose it is.
    private readonly Company? company;

    private Document Build()
    {
        var name = ClientName.Trim();
        var client = name.Length == 0 ? null : ClientDirectory.Find(Services.Store.ListClients(), name);
        var due = Due is { } picked ? DateOnly.FromDateTime(picked.Date) : (DateOnly?)null;
        // One brought in from a spreadsheet is a draft like any other once it's changed here, as on the PC: its totals
        // are worked out from its lines rather than left empty.
        var taken = DocumentDefaults.TakenInHand(start.Document);
        // The company it had goes in as it was, and the one picked beside it, so another company's currency and VAT
        // take the place of the first one's, as on the PC.
        var typed = taken with
        {
            Customer = VatRules.Stamp(start.Document.Customer.Named(name, client), client),
            DueOrExpiryDate = due ?? start.Document.DueOrExpiryDate,
            Reference = Reference.Trim().Length > 0 ? Reference.Trim() : null,
            Notes = Notes.Trim().Length > 0 ? Notes.Trim() : null,
            Lines = [.. Lines.Select(l => l.ToLine()).OfType<Line>()],
        };
        // Worked out again from the lines; one whose figures stay as they came (read from an old PDF) keeps them.
        if (typed.Origin == DocumentOrigin.New)
            typed = typed with { Subtotal = null, TaxTotal = null, Total = null };
        return Services.Billing.Complete(typed, PickedCompany == company ? null : PickedCompany);
    }

    // The currency the document is in, which each line's amount shows.
    private string? currency;

    private void Show()
    {
        var doc = Build();
        currency = doc.Currency;
        foreach (var line in Lines)
            line.ShowIn(currency);
        Total = Money.Show(doc.Total ?? 0, doc.Currency);
        var notes = new List<string>();
        if (doc.Discount() is > 0 and var discount)
            notes.Add("After a discount of " + Money.Show(discount, doc.Currency));
        if (doc.TaxTotal is { } tax && tax != 0)
            notes.Add("Includes VAT of " + Money.Show(tax, doc.Currency));
        TotalNote = string.Join(". ", notes);
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(TotalNote));
        OnPropertyChanged(nameof(HasTotalNote));
    }

    private bool Keep()
    {
        if (ClientName.Trim().Length == 0)
            return false;
        Services.Billing.Save(start with { Document = Build() });
        kept = true;
        changed = false;
        return true;
    }

    [RelayCommand]
    private void Save()
    {
        if (!isNew && !changed)
        {
            Shell.Back();
            return;
        }
        if (!isNew && Services.Billing.Get(start.Id) is { } now && !PhoneBilling.CanChange(now))
        {
            Say("It can't be changed any more: it was made final or put in Xero meanwhile.", problem: true);
            return;
        }
        if (!Keep())
        {
            Say("Say who it's for first.", problem: true);
            return;
        }
        Shell.Back();
        if (isNew)
            Shell.Go(new DocumentViewModel(Shell, start.Id));
        Shell.DocumentsChanged();
        Shell.Tell(isNew ? "Kept as a draft." : "Changed.");
    }

    /// <summary>Behind another app Android may close Ignis at any moment, so what's typed is kept as a draft first.</summary>
    public override void GoingAway()
    {
        if (changed && Keep())
            Shell.DocumentsChanged();
    }

    /// <summary>Taken off by something other than Back, such as a widget tapped: what's typed is kept as a draft too.</summary>
    public override void Closed() => GoingAway();

    /// <summary>Back with something typed asks first; Back again on the question is Leave, as the button under it.</summary>
    public override bool TakesBack()
    {
        if (!changed)
            return false;
        if (AskingToLeave)
        {
            Leave();
            return false;
        }
        AskingToLeave = true;
        return true;
    }

    [RelayCommand]
    private void Stay() => AskingToLeave = false;

    [RelayCommand]
    private void LeaveIt()
    {
        AskingToLeave = true;
        Leave();
        Shell.Back();
    }

    // What was typed is let go of, so closing the screen doesn't keep it after all.
    private void Leave()
    {
        // Kept meanwhile as the app went out of sight: put back as it was.
        if (kept)
        {
            if (isNew)
                Services.Billing.Delete(start.Id);
            else
                Services.Billing.Save(start);
            Shell.DocumentsChanged();
        }
        changed = false;
    }
}

/// <summary>A package or item on the price list: its name and what it comes to.</summary>
public sealed record PriceChoice(PriceEntry Entry)
{
    public string Name => Entry.Name;

    public string Price => Money.Show(Entry.Total);
}

/// <summary>One line being typed: what it is, how many, and the price each. With neither, it is only words.</summary>
public sealed partial class LineEdit : ObservableObject
{
    private readonly Line? start;
    private readonly Action? changed;

    // How many and the price as the boxes first showed them: left as they are, the line keeps what it had.
    private readonly string startQuantity, startPrice;

    public LineEdit(Line? line, Action changed)
    {
        start = line;
        Description = line?.Description ?? "";
        Quantity = startQuantity = line is null ? "1" : Plain(line.Quantity);
        Price = startPrice = Plain(line?.UnitPrice);
        this.changed = changed;
    }

    [ObservableProperty] public partial string Description { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Amount))]
    public partial string Quantity { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Amount))]
    public partial string Price { get; set; }

    /// <summary>The item it's for, as on the PC, when it came from the price list.</summary>
    public string Item => start?.Product ?? "";

    public bool HasItem => Item.Length > 0;

    public string Amount => ToLine() is { IsPriced: true } line ? Money.Show(line.Amount(), currency) : "";

    private string? currency;

    /// <summary>The currency its amount is shown in: the document's.</summary>
    internal void ShowIn(string? code)
    {
        if (currency == code)
            return;
        currency = code;
        OnPropertyChanged(nameof(Amount));
    }

    partial void OnDescriptionChanged(string value) => changed?.Invoke();
    partial void OnQuantityChanged(string value) => changed?.Invoke();
    partial void OnPriceChanged(string value) => changed?.Invoke();

    /// <summary>The line as typed; null when nothing was.</summary>
    public Line? ToLine()
    {
        // A box nobody typed in keeps the line's own figure, which may have more decimals than the box shows.
        var quantity = Quantity == startQuantity ? start?.Quantity : Typed(Quantity);
        var price = Price == startPrice ? start?.UnitPrice : Typed(Price);
        if (Description.Trim().Length == 0 && price is null && !HasItem)
            return null;
        // No price typed: a line of words, whatever stands under how many.
        if (price is null)
            quantity = null;
        else
            quantity ??= 1;
        return (start ?? new Line { Description = "" }) with { Description = Description.Trim(), Quantity = quantity, UnitPrice = price, SourceLineTotal = null };
    }

    // To four decimals, as the PC's boxes and Xero keep them.
    private static string Plain(decimal? value) => value is { } number ? Calculator.Plain(number) : "";

    private static decimal? Typed(string text) => Calculator.Amount(text) is { } number ? Math.Round(number, 4, MidpointRounding.AwayFromZero) : null;
}
