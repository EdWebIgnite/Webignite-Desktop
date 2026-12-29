using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// Invoices or quotes, newest first, with the line that says where things stand ("4 invoices, R 5 600.00
/// owed, 1 overdue"); tap one to see it, or make a new one. Invoices first, as what's owed matters most away from the desk.
/// </summary>
public sealed partial class BillingViewModel(PhoneShell shell) : BusinessPage(shell)
{
    public override string Title => "Billing";

    public override bool IsMoney => true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsInvoices), nameof(NewText))]
    public partial bool ShowsQuotes { get; set; }

    public bool ShowsInvoices => !ShowsQuotes;

    partial void OnShowsQuotesChanged(bool value) => Filter();

    [RelayCommand]
    private void ShowInvoices() => ShowsQuotes = false;

    [RelayCommand]
    private void ShowQuotes() => ShowsQuotes = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching))]
    public partial string Search { get; set; } = "";

    public bool IsSearching => Search.Trim().Length > 0;

    partial void OnSearchChanged(string value) => Filter();

    [RelayCommand]
    private void ClearSearch() => Search = "";

    public IReadOnlyList<DocumentRow> Documents { get; private set; } = [];

    public string Headline { get; private set; } = "";

    public bool IsEmpty => read && Documents.Count == 0;

    public string EmptyText => IsSearching ? "Nothing matches that."
        : ShowsQuotes ? "No quotes have come over from the PC yet." : "No invoices have come over from the PC yet.";

    private sealed record Kept(IReadOnlyList<DocumentRow> Rows, string Headline)
    {
        public static readonly Kept None = new([], "");
    }

    private Kept invoices = Kept.None;
    private Kept quotes = Kept.None;
    private bool read;

    protected override Action Read()
    {
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        var own = Services.Billing.Own;
        Kept Of(DocumentKind kind)
        {
            var all = Services.Store.List(kind);
            return new([.. all.OrderByDescending(d => d.Document.Date ?? DateOnly.MinValue).ThenByDescending(d => d.Updated)
                .Select(d => new DocumentRow(d, today))], all.Count == 0 ? "" : DocumentHeadline.For(kind, all, today, own));
        }
        var (bills, offers) = (Of(DocumentKind.Invoice), Of(DocumentKind.Quote));
        return () =>
        {
            (invoices, quotes, read) = (bills, offers, true);
            Filter();
        };
    }

    // Switching between invoices and quotes, and typing, only pick from what is already read.
    private void Filter()
    {
        var kept = ShowsQuotes ? quotes : invoices;
        Headline = kept.Headline;
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        var filter = new DocumentFilter(Search);
        IReadOnlyList<DocumentRow> found = IsSearching ? [.. kept.Rows.Where(d => filter.Matches(d.Stored, today))] : kept.Rows;
        if (!ShownRows.Same(Documents, found, d => (d.Stored.Id, d.Heading, d.Subheading, d.Total, d.Status, d.Detail)))
        {
            Documents = found;
            OnPropertyChanged(nameof(Documents));
        }
        OnPropertyChanged(nameof(Headline));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
    }

    public string NewText => ShowsQuotes ? "New quote" : "New invoice";

    [RelayCommand]
    private void New() => Shell.Go(DocumentEditViewModel.New(Shell, ShowsQuotes ? DocumentKind.Quote : DocumentKind.Invoice));

    [RelayCommand]
    private void Open(DocumentRow row) => Shell.Go(new DocumentViewModel(Shell, row.Stored.Id));
}
