using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Documents;

namespace Webignite.Phone.ViewModels;

/// <summary>Every client from the PC, A to Z, with who to speak to and, once the money is unlocked, what they owe; tap one for their page.</summary>
public sealed partial class ClientsViewModel(PhoneShell shell) : BusinessPage(shell)
{
    public override string Title => "Clients";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching))]
    public partial string Search { get; set; } = "";

    public bool IsSearching => Search.Trim().Length > 0;

    partial void OnSearchChanged(string value) => Filter();

    [RelayCommand]
    private void ClearSearch() => Search = "";

    public IReadOnlyList<ClientRow> Clients { get; private set; } = [];

    /// <summary>"6 clients, R 4 500.00 owed by 2", as on the PC; "6 clients" while the money is locked.</summary>
    public string Headline { get; private set; } = "";

    public bool IsEmpty => read && Clients.Count == 0;

    public string EmptyText => IsSearching ? "No client matches that."
        : "Your clients come over from the PC. None have come yet: on the PC, pick Sync now, then pull this list down.";

    /// <summary>The amounts are left out until the fingerprint: the link that asks for it.</summary>
    public bool HidesMoney => Shell.MoneyIsLocked && all.Any(c => c.IsOwing);

    [RelayCommand]
    private Task<bool> ShowMoney() => Shell.UnlockMoneyAsync();

    public override void MoneyChanged() => Filter();

    private IReadOnlyList<ClientRow> all = [];
    private string withMoney = "";

    /// <summary>Set once the clients have been read, so "None have come yet" isn't said while they are.</summary>
    private bool read;

    protected override Action Read()
    {
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        var clients = ClientDirectory.SummariseAll(Services.Store.ListClients(), Services.Store.List(), [], [], today);
        var headline = clients.Count == 0 ? "" : ClientDirectory.Headline(clients);
        IReadOnlyList<ClientRow> rows = [.. clients
            .OrderBy(c => c.Client.Called, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new ClientRow(c.Client, c.Owed, c.OwedShown))];
        return () =>
        {
            (all, withMoney, read) = (rows, headline, true);
            Filter();
        };
    }

    // Typing filters what is already read, so the list keeps up with the letters.
    private void Filter()
    {
        var locked = Shell.MoneyIsLocked;
        Headline = !locked || all.Count == 0 ? withMoney : all.Count == 1 ? "1 client" : all.Count + " clients";
        IReadOnlyList<ClientRow> found = [.. all.Where(c => ClientDirectory.MatchesWords(c.Client, Search)).Select(c => locked ? c with { Owed = 0 } : c)];
        if (!ShownRows.Same(Clients, found, c => (c.Client.Id, c.Name, c.Detail, c.OwedText)))
        {
            Clients = found;
            OnPropertyChanged(nameof(Clients));
        }
        OnPropertyChanged(nameof(Headline));
        OnPropertyChanged(nameof(HidesMoney));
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
