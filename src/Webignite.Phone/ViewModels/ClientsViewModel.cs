using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Documents;

namespace Webignite.Phone.ViewModels;

/// <summary>Every client from the PC, A to Z, with who to speak to and what they owe; tap one for their page.</summary>
public sealed partial class ClientsViewModel(PhoneShell shell) : BusinessPage(shell)
{
    public override string Title => "Clients";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching))]
    public partial string Search { get; set; } = "";

    public bool IsSearching => Search.Trim().Length > 0;

    partial void OnSearchChanged(string value) => Reload();

    [RelayCommand]
    private void ClearSearch() => Search = "";

    public IReadOnlyList<ClientRow> Clients { get; private set; } = [];

    /// <summary>"6 clients, R 4 500.00 owed by 2", as on the PC.</summary>
    public string Headline { get; private set; } = "";

    public bool IsEmpty => Clients.Count == 0;

    public string EmptyText => IsSearching ? "No client matches that."
        : "Your clients come over from the PC. None have come yet: on the PC, pick Sync now, then pull this list down.";

    protected override void Reload()
    {
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        var all = ClientDirectory.SummariseAll(Services.Store.ListClients(), Services.Store.List(), [], [], today);
        Headline = all.Count == 0 ? "" : ClientDirectory.Headline(all);
        Clients = [.. all.Where(c => ClientDirectory.MatchesWords(c.Client, Search))
            .OrderBy(c => c.Client.Called, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new ClientRow(c.Client, c.Owed, c.OwedShown))];
        OnPropertyChanged(nameof(Clients));
        OnPropertyChanged(nameof(Headline));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
    }

    [RelayCommand]
    private void Open(ClientRow row) => Shell.Go(new ClientViewModel(Shell, row.Client.Id));
}

/// <summary>One client in the list: what they're called, who to speak to, and what's owed.</summary>
public sealed record ClientRow(Client Client, decimal Owed, string OwedShown)
{
    public string Name => Client.Called;

    /// <summary>The contact person, or the email address when there's nobody named.</summary>
    public string Detail => Client.ContactPerson is { Length: > 0 } person ? person.Trim() : Client.Email?.Trim() ?? "";

    public bool HasDetail => Detail.Length > 0;

    public string OwedText => Owed > 0 ? OwedShown + " owed" : "";

    public bool IsOwing => Owed > 0;
}
