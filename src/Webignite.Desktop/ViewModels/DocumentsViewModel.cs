using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;
using Webignite.Core.Layout;

namespace Webignite.Desktop.ViewModels;

/// <summary>The Quotes or Invoices module: a list, and the editor when one is open.</summary>
public partial class DocumentsViewModel : ViewModelBase, IHasSpot, IRefreshable, IHoldsWork, ITabTitle, IGoesBack
{
    public string? TabTitle => Editor?.Title;

    public bool HoldsWork => Editor is not null;

    public bool ReadyToClose()
    {
        Editor?.Keep();
        return true;
    }

    private readonly AppServices services;

    public DocumentsViewModel(DocumentKind kind, AppServices services)
    {
        Kind = kind;
        this.services = services;
        ShowChips = ShowChoices(kind, services.OwnBilling).Select(c => new FilterChip(c.Label, () => Show = c.Value) { IsOn = c.Value == DocumentShow.All }).ToList();
        Companies = new CompanySwitch(services, Refresh);
        Refresh();
    }

    public DocumentKind Kind { get; }
    public string Title => Kind == DocumentKind.Quote ? "Quotes" : "Invoices";
    public string NewLabel => Kind == DocumentKind.Quote ? "New quote" : "New invoice";
    public string EmptyTitle => Kind == DocumentKind.Quote ? "No quotes yet" : "No invoices yet";
    public string EmptyText => services.OwnBilling
        ? "Start one here, or ask Claude or ChatGPT to prepare one. It waits on this PC until you email it."
        : "Start one here, or ask Claude or ChatGPT to prepare one. It waits on this PC until you send it to Xero.";

    /// <summary>Whether Xero is used: off, Bring in from Xero is hidden.</summary>
    public bool UsesXero => services.UsesXero;
    public string EmptyIcon => Kind == DocumentKind.Quote ? "Quotes" : "Invoices";

    public ObservableCollection<DocumentRow> Rows { get; } = [];

    /// <summary>All companies or one: the list, the figures and a new document follow it.</summary>
    public CompanySwitch Companies { get; }

    /// <summary>Nothing saved at all, so the page shows how to start.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAny))]
    public partial bool IsEmpty { get; set; }

    public bool HasAny => !IsEmpty;

    /// <summary>There are some, but the search and filters hide them all.</summary>
    public bool NoMatches => !IsEmpty && Rows.Count == 0;

    public bool ShowTable => Rows.Count > 0;

    /// <summary>The quick filters above the list. Quotes are never overdue, and are accepted rather than paid.</summary>
    /// <summary>With quotes and invoices made in Webignite, the chips speak of sent rather than Xero.</summary>
    public static IReadOnlyList<Choice<DocumentShow>> ShowChoices(DocumentKind kind, bool own = false) => kind == DocumentKind.Quote
        ?
        [
            new("All", DocumentShow.All),
            new(own ? "Not sent yet" : "Not in Xero yet", DocumentShow.NotInXero),
            new(own ? "Sent" : "In Xero", DocumentShow.InXero),
            new("Accepted", DocumentShow.Settled),
        ]
        :
        [
            new("All", DocumentShow.All),
            new(own ? "Not sent yet" : "Not in Xero yet", DocumentShow.NotInXero),
            new(own ? "Sent" : "In Xero", DocumentShow.InXero),
            new("Overdue", DocumentShow.Overdue),
            new("Paid", DocumentShow.Settled),
        ];

    public IReadOnlyList<FilterChip> ShowChips { get; }

    public static IReadOnlyList<Choice<DocumentPeriod>> PeriodChoices { get; } =
    [
        new("Any date", DocumentPeriod.AllTime),
        new("This month", DocumentPeriod.ThisMonth),
        new("Last month", DocumentPeriod.LastMonth),
        new("This tax year", DocumentPeriod.ThisTaxYear),
    ];

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    public partial DocumentShow Show { get; set; } = DocumentShow.All;

    [ObservableProperty]
    public partial Choice<DocumentPeriod> PeriodChoice { get; set; } = PeriodChoices[0];

    /// <summary>"3 of 12, R 9 450.00" when filtered, so the total of what's showing is always to hand.</summary>
    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    /// <summary>The line under the title: "4 invoices, R 5 600.00 owed, 1 overdue".</summary>
    [ObservableProperty]
    public partial string Headline { get; set; } = "";

    public bool IsFiltered => Filter.IsActive;

    /// <summary>The three figures at the top; clicking one shows the rows behind it, clicking it again shows all.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DocumentTileRow> Tiles { get; set; } = [];

    /// <summary>The line under a short list, or null when the list is long, filtered or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHint))]
    public partial DocumentHint? Hint { get; set; }

    public bool HasHint => Hint is not null;

    /// <summary>
    /// Numbers on more than one made here (both PCs made one final before either heard of the other's): what to do
    /// about it, or null.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasClash))]
    public partial string? Clash { get; set; }

    public bool HasClash => Clash is not null;

    /// <summary>Does what the hint offers: shows the filter it names, or starts a new one.</summary>
    [RelayCommand]
    private void FollowHint()
    {
        if (Hint?.Show is { } show)
            Show = show;
        else
            New();
    }

    private DocumentFilter Filter => new(Search, Show, PeriodChoice?.Value ?? DocumentPeriod.AllTime);

    partial void OnSearchChanged(string value) => Refresh();
    partial void OnShowChanged(DocumentShow value)
    {
        var choices = ShowChoices(Kind);
        for (var i = 0; i < ShowChips.Count; i++)
            ShowChips[i].IsOn = choices[i].Value == value;
        Refresh();
    }
    partial void OnPeriodChoiceChanged(Choice<DocumentPeriod> value) => Refresh();

    [RelayCommand]
    private void ClearFilters()
    {
        Search = "";
        Show = DocumentShow.All;
        PeriodChoice = PeriodChoices[0];
    }

    /// <summary>The open document, or null while the list is showing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListing), nameof(TabTitle), nameof(CanGoBack))]
    public partial DocumentEditorViewModel? Editor { get; set; }

    // Whatever replaces an open editor, what was typed in it is saved first.
    partial void OnEditorChanging(DocumentEditorViewModel? oldValue, DocumentEditorViewModel? newValue) => oldValue?.Keep();

    public bool IsListing => Editor is null;

    // Back from an open quote or invoice is its own Back: what was typed is saved, then the list shows.
    public bool CanGoBack => Editor is not null;

    public void GoBack() => Editor?.BackCommand.Execute(null);

    public string Spot => Editor is { } open ? open.Spot : "";

    public bool ShowSpot(string spot)
    {
        if (spot.Length == 0)
        {
            GoBack();
            return IsListing;
        }
        if (services.Documents.Get(spot) is not { } stored)
            return false;
        OpenDocument(stored);
        return true;
    }

    [RelayCommand]
    private void New() => Editor = new DocumentEditorViewModel(Kind, services, Close) { DeleteIt = Delete };

    /// <summary>What bringing in from Xero by hand found, under the heading.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasXeroMessage))]
    public partial string XeroMessage { get; set; } = "";

    public bool HasXeroMessage => XeroMessage.Length > 0;

    [ObservableProperty] public partial bool BringingIn { get; private set; }

    /// <summary>Reads Xero now for quotes and invoices made there, rather than waiting for the next look.</summary>
    [RelayCommand]
    private async Task BringInFromXero()
    {
        if (BringingIn)
            return;
        BringingIn = true;
        XeroMessage = "Reading Xero…";
        try
        {
            var news = await services.Work.Run("Bringing in quotes and invoices from Xero", () => services.XeroDocuments.RunAsync());
            XeroMessage = news.Problem ?? news.Summary;
            Refresh();
        }
        finally
        {
            BringingIn = false;
        }
    }

    [RelayCommand]
    private void Open(DocumentRow row) => Editor = new DocumentEditorViewModel(row.Stored, services, Close) { DeleteIt = Delete };

    /// <summary>Opens a quote or invoice, e.g. from search.</summary>
    public void OpenDocument(StoredDocument stored) => Editor = new DocumentEditorViewModel(services.Documents.Get(stored.Id) ?? stored, services, Close) { DeleteIt = Delete };

    private void Close()
    {
        Editor = null;
        Refresh();
    }

    public void Refresh()
    {
        var all = services.Documents.List(Kind).Where(d => Companies?.Passes(d.Document.CompanyId) != false).ToList();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var shown = Filter.Apply(all, today);
        Rows.Clear();
        var clients = services.Clients.List().SelectMany(c => c.FormerNames.Append(c.Name)).Select(Webignite.Core.Clients.ClientDirectory.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var stored in shown)
            Rows.Add(new DocumentRow(stored, today)
            {
                Badge = Companies?.Badge(stored.Document.CompanyId),
                OwnMode = services.OwnBilling,
                UsesXero = services.UsesXero,
                HasClient = clients.Contains(Webignite.Core.Clients.ClientDirectory.Key(stored.Document.Customer.Name)),
            });
        IsEmpty = all.Count == 0;
        Clash = OwnInvoicing.Clashes(all) is { Count: > 0 } clashes
            ? $"{string.Join(", ", clashes)} {(clashes.Count == 1 ? "is" : "are")} on two {(Kind == DocumentKind.Quote ? "quotes" : "invoices")}: both PCs made one final at the same time. Void one{(clashes.Count == 1 ? "" : " of each")} and make it final again, so it gets a new number."
            : null;
        Headline = DocumentHeadline.For(Kind, all, today, services.OwnBilling);
        Tiles = [.. DocumentTiles.For(Kind, all, today).Select(t => new DocumentTileRow(t, Show == t.Show, () => Show = Show == t.Show ? DocumentShow.All : t.Show))];
        Hint = ListHints.Shows(Rows.Count, Filter.IsActive) ? DocumentHeadline.Hint(Kind, all, today, services.OwnBilling) : null;
        Summary = Filter.IsActive ? $"{shown.Count} of {all.Count}, {Money.ShowSum(shown, d => d.Document.Total ?? 0)}" : "";
        // An open one that was waiting for signal shows its number once it has one.
        Editor?.HeardChange();
        OnPropertyChanged(nameof(NoMatches));
        OnPropertyChanged(nameof(ShowTable));
        OnPropertyChanged(nameof(IsFiltered));
        ShowWaitingImport();
    }
}

/// <summary>One figure at the top of the quote or invoice list, as a button that shows the rows behind it.</summary>
public sealed partial class DocumentTileRow(DocumentTile tile, bool isOn, Action pick)
{
    public string Label => tile.Label;
    public string Amount => tile.Amount;
    public string Count => tile.Count;
    public bool Problem => tile.Problem;
    public bool IsOn => isOn;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void Pick() => pick();
}
