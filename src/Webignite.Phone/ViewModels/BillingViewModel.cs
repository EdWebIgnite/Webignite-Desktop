using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// Invoices or quotes from the PC, newest first, with the line that says where things stand ("4 invoices, R 5 600.00
/// owed, 1 overdue"); tap one to see it. Invoices first, as what's owed matters most away from the desk.
/// </summary>
public sealed partial class BillingViewModel(PhoneShell shell) : BusinessPage(shell)
{
    public override string Title => "Billing";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsInvoices))]
    public partial bool ShowsQuotes { get; set; }

    public bool ShowsInvoices => !ShowsQuotes;

    partial void OnShowsQuotesChanged(bool value) => Reload();

    [RelayCommand]
    private void ShowInvoices() => ShowsQuotes = false;

    [RelayCommand]
    private void ShowQuotes() => ShowsQuotes = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching))]
    public partial string Search { get; set; } = "";

    public bool IsSearching => Search.Trim().Length > 0;

    partial void OnSearchChanged(string value) => Reload();

    [RelayCommand]
    private void ClearSearch() => Search = "";

    public IReadOnlyList<DocumentRow> Documents { get; private set; } = [];

    public string Headline { get; private set; } = "";

    public bool IsEmpty => Documents.Count == 0;

    public string EmptyText => IsSearching ? "Nothing matches that."
        : ShowsQuotes ? "No quotes have come over from the PC yet." : "No invoices have come over from the PC yet.";

    protected override void Reload()
    {
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        var kind = ShowsQuotes ? DocumentKind.Quote : DocumentKind.Invoice;
        var own = Services.Store.GetSetting<DocumentSettings>("documents")?.MakeInWebignite ?? false;
        var all = Services.Store.List(kind);
        Headline = all.Count == 0 ? "" : DocumentHeadline.For(kind, all, today, own);
        var filter = new DocumentFilter(Search);
        Documents = [.. all.Where(d => filter.Matches(d, today))
            .OrderByDescending(d => d.Document.Date ?? DateOnly.MinValue).ThenByDescending(d => d.Updated)
            .Select(d => new DocumentRow(d, today))];
        OnPropertyChanged(nameof(Documents));
        OnPropertyChanged(nameof(Headline));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
    }

    [RelayCommand]
    private void Open(DocumentRow row) => Shell.Go(new DocumentViewModel(Shell, row.Stored.Id));
}
