using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Layout;

namespace Webignite.Desktop.ViewModels;

/// <summary>The Clients module: a searchable list, and one client's page when one is open.</summary>
public partial class ClientsViewModel : ViewModelBase, IHasSpot, IRefreshable, IHoldsWork, ITabTitle, IHasPanes, IGoesBack, IDisposable
{
    public string? TabTitle => Detail?.Title;

    public bool HoldsWork => Detail is not null;

    // Saved as when another client is opened; one with something to fix stays.
    public bool ReadyToClose() => Detail?.Leave() != false;

    public void Dispose()
    {
        Detail?.Left();
        GC.SuppressFinalize(this);
    }

    private readonly AppServices services;
    private List<ClientRow> all = [];

    /// <summary>Whether Xero is used: off, Bring in from Xero is hidden.</summary>
    public bool UsesXero => services.UsesXero;

    public ClientsViewModel(AppServices services)
    {
        this.services = services;
        Panels = new PanelsViewModel(services.Settings, "clients", [("list", "Client list"), ("detail", "Open client")]);
        Refresh();
    }

    /// <summary>The client list and the open client side by side, moved, resized and hidden as on Mail.</summary>
    public PanelsViewModel Panels { get; }

    public ObservableCollection<ClientRow> Rows { get; } = [];
    public ObservableCollection<string> Suggestions { get; } = [];

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListing), nameof(HasDetail), nameof(TabTitle), nameof(CanGoBack))]
    public partial ClientDetailViewModel? Detail { get; set; }

    public bool IsListing => Detail is null;
    public bool HasDetail => Detail is not null;

    // Back from a quote opened on a client goes to the client; back from the client closes it. Each saves what was typed.
    public bool CanGoBack => Detail is not null;

    public void GoBack()
    {
        if (Detail?.Editor is { } editor)
            editor.BackCommand.Execute(null);
        else
            Detail?.BackCommand.Execute(null);
    }

    public string Spot => Detail is not { } open ? "" : !open.IsSaved ? "new" : open.Editor is { } document ? $"{open.ClientId}/{document.Spot}" : open.ClientId;

    public bool ShowSpot(string spot)
    {
        var parts = spot.Split('/');
        if (spot.Length == 0)
        {
            Detail?.BackCommand.Execute(null);
            return IsListing;
        }
        if (services.Clients.Get(parts[0]) is not { } client)
            return false;
        var document = parts.Length > 1 ? services.Documents.Get(parts[1]) : null;
        if (parts.Length > 1 && document is null)
            return false;
        if (Detail?.ClientId != client.Id)
            OpenClient(client);
        if (Detail?.ClientId != client.Id)
            return false; // the one open has something to fix first
        if (document is not null)
            Detail.ShowDocument(document);
        else
            Detail.Editor?.BackCommand.Execute(null);
        return true;
    }

    partial void OnDetailChanging(ClientDetailViewModel? oldValue, ClientDetailViewModel? newValue) => oldValue?.Left();

    partial void OnDetailChanged(ClientDetailViewModel? value)
    {
        foreach (var row in all)
            row.IsOpen = value is not null && row.Client.Id == value.ClientId;
        // A quote opened on the client is a place of its own for the back arrow.
        if (value is not null)
            value.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ClientDetailViewModel.Editor))
                    OnPropertyChanged(nameof(Spot));
            };
        // Opening a client brings its pane back if it was hidden.
        if (value is not null && !Panels["detail"].IsShown)
            Panels["detail"].IsShown = true;
    }

    /// <summary>Shows a client in the right-hand pane, saving the one open there first.</summary>
    private void Show(ClientDetailViewModel next)
    {
        if (Detail is { } open && !open.Leave())
            return;
        Detail = next;
    }

    /// <summary>The line under the title: "6 clients, R 4 500.00 owed by 2".</summary>
    [ObservableProperty]
    public partial string Headline { get; set; } = "";

    public bool IsEmpty => all.Count == 0;
    public bool HasSuggestions => Suggestions.Count > 0;
    public bool NoMatches => all.Count > 0 && Rows.Count == 0;

    /// <summary>The line under a short list, or null when the list is long, searched or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHint))]
    public partial ClientHint? Hint { get; set; }

    public bool HasHint => Hint is not null;

    /// <summary>Does what the hint offers: opens the client it names, or starts a new one.</summary>
    [RelayCommand]
    private void FollowHint()
    {
        if (Hint?.Open is { } client)
            OpenClient(client);
        else
            New();
    }

    partial void OnSearchChanged(string value) => Filter();

    [RelayCommand]
    private void New() => Show(new ClientDetailViewModel(new Client { Id = Client.NewId(), Name = "" }, isNew: true, services, Close));

    [RelayCommand]
    private void Open(ClientRow row)
    {
        if (Detail?.ClientId != row.Client.Id)
            Show(new ClientDetailViewModel(row.Client, isNew: false, services, Close));
    }

    /// <summary>Opens a client's page, e.g. from search or after Undo brought it back.</summary>
    public void OpenClient(Client client)
    {
        Refresh();
        Show(new ClientDetailViewModel(client, isNew: false, services, Close));
    }

    /// <summary>What bringing clients in from Xero by hand did.</summary>
    [ObservableProperty] public partial string XeroMessage { get; set; } = "";

    [ObservableProperty] public partial bool BringingIn { get; set; }

    /// <summary>Xero's customers as clients now, rather than waiting for the next look.</summary>
    [RelayCommand]
    private async Task BringInFromXero()
    {
        BringingIn = true;
        XeroMessage = "Reading Xero's contacts…";
        try
        {
            var news = await services.Work.Run("Bringing clients in from Xero", () => services.XeroClients.RunAsync());
            XeroMessage = news.Problem ?? (news.Summary.Length > 0 ? news.Summary + "." : "Everyone in Xero is here already. Suppliers and archived contacts aren't brought in.");
            Refresh();
        }
        finally
        {
            BringingIn = false;
        }
    }

    [RelayCommand]
    private void AddSuggested(string name)
    {
        var client = services.Clients.Add(name);
        Files.FolderOffers.Offer(services, client);
        Refresh();
        Show(new ClientDetailViewModel(client, isNew: false, services, Close));
    }

    private void Close()
    {
        Detail = null;
        Refresh();
    }

    public void Refresh()
    {
        Detail?.Refresh();
        var clients = services.Clients.List();
        var documents = services.Documents.List();
        var tasks = services.Store.ListTasks();
        var today = DateOnly.FromDateTime(DateTime.Today);
        all = ClientDirectory.SummariseAll(clients, documents, tasks, [], today)
            .Select(summary => new ClientRow(summary) { IsOpen = Detail?.ClientId == summary.Client.Id })
            .ToList();
        Headline = ClientDirectory.Headline(all.Select(r => r.Summary).ToList());
        Suggestions.Clear();
        foreach (var name in ClientDirectory.UnsavedNames(clients, documents))
            Suggestions.Add(name);
        Filter();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasSuggestions));
    }

    private void Filter()
    {
        var words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Rows.Clear();
        foreach (var row in all.Where(r => words.All(r.Contains)))
            Rows.Add(row);
        Hint = ListHints.Shows(Rows.Count, words.Length > 0) ? ClientDirectory.Hint(all.Select(r => r.Summary).ToList()) : null;
        OnPropertyChanged(nameof(NoMatches));
    }
}

/// <summary>One line in the clients list.</summary>
public sealed partial class ClientRow(ClientSummary summary) : ViewModelBase
{
    public bool HasEmail => !string.IsNullOrWhiteSpace(Summary.Client.Email);
    public bool HasPhone => !string.IsNullOrWhiteSpace(Summary.Client.Phone);

    public ClientSummary Summary { get; } = summary;

    /// <summary>This client is the one open in the right-hand pane.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    public Client Client => Summary.Client;
    /// <summary>The company when they have one; the name invoices go to then leads the line beneath.</summary>
    public string Name => Client.Called;
    public string Contact => string.Join("  ·  ", new[] { Client.Called == Client.Name ? null : Client.Name, Client.ContactPerson, Client.Email, Client.Phone }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public bool HasContact => Contact.Length > 0;
    public string Owed => Summary.Owed == 0 ? "" : Summary.OwedShown;

    /// <summary>Some of what this client owes is past its due date: the row gets the bold edge.</summary>
    public bool HasOverdue => Summary.Documents.Any(d => Receivables.IsOverdue(d, DateOnly.FromDateTime(DateTime.Today)));
    public string? OverdueTip => HasOverdue
        ? Money.ShowSum(Summary.Documents.Where(d => Receivables.IsOverdue(d, DateOnly.FromDateTime(DateTime.Today))), Receivables.Outstanding) + " of it is overdue" : null;
    public string Work
    {
        get
        {
            var quotes = Summary.Documents.Count(d => d.Document.Kind == DocumentKind.Quote);
            var invoices = Summary.Documents.Count(d => d.Document.Kind == DocumentKind.Invoice);
            var parts = new List<string>();
            if (Client.Suggested is { } waiting && ClientSuggestions.Changes(Client, waiting).Count > 0)
                parts.Add(waiting.NewClient ? $"added by {waiting.Who}, to check" : $"changes from {waiting.Who} to check");
            if (quotes > 0) parts.Add(quotes == 1 ? "1 quote" : $"{quotes} quotes");
            if (invoices > 0) parts.Add(invoices == 1 ? "1 invoice" : $"{invoices} invoices");
            if (Summary.OpenTasks.Count > 0) parts.Add(Summary.OpenTasks.Count == 1 ? "1 task" : $"{Summary.OpenTasks.Count} tasks");
            if (Onboarding.InProgress(Client)) parts.Add("new site: " + Onboarding.Progress(Client));
            return parts.Count == 0 ? "Nothing yet" : string.Join(", ", parts);
        }
    }

    public bool Contains(string word) =>
        new[] { Client.Name, Client.Company, Client.ContactPerson, Client.Email, Client.Phone, Client.Website }
            .Any(s => s?.Contains(word, StringComparison.OrdinalIgnoreCase) == true);
}
