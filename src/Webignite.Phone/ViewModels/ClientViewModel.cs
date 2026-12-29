using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Documents;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// One client's page, as it came from the PC: who to speak to (call or mail them in one tap), their people, and
/// their quotes and invoices with what's owed once the money is unlocked.
/// </summary>
public sealed partial class ClientViewModel(PhoneShell shell, string clientId) : PhonePage(shell)
{
    public Client? Client { get; private set; }

    public override object? Shows => clientId;

    public override string Title => Client?.Called ?? "Client";

    /// <summary>The name quotes and invoices go to, when they're known by a company name.</summary>
    public override string? Subtitle => Client is { } client && client.Called != client.Name ? client.Name : null;

    public string ContactPerson => Client?.ContactPerson?.Trim() ?? "";
    public bool HasContactPerson => ContactPerson.Length > 0;
    public string PhoneNumber => Client?.Phone?.Trim() ?? "";
    public bool HasPhone => PhoneNumber.Length > 0;
    public string Email => Client?.Email?.Trim() ?? "";
    public bool HasEmail => Email.Length > 0;
    public string Website => Client?.Website?.Trim() ?? "";
    public bool HasWebsite => Website.Length > 0;
    public string Address => Client?.Address?.Trim() ?? "";
    public bool HasAddress => Address.Length > 0;
    public string Notes => Client?.Notes?.Trim() ?? "";
    public bool HasNotes => Notes.Length > 0;

    /// <summary>The people at this client, from Contacts.</summary>
    public IReadOnlyList<PersonRow> People { get; private set; } = [];

    public bool HasPeople => People.Count > 0;

    public IReadOnlyList<DocumentRow> Documents { get; private set; } = [];

    public bool HasDocuments => Documents.Count > 0 && !Shell.MoneyIsLocked;

    /// <summary>They have quotes or invoices, out of sight until the fingerprint: the button that asks for it.</summary>
    public bool HidesMoney => Documents.Count > 0 && Shell.MoneyIsLocked;

    public bool CanAddTask => Services.CanChange && Services.Sync.State.Me is { } me && Services.Sync.MyWorkOf(me) is not null;

    [RelayCommand]
    private void AddTask()
    {
        if (Client is { } client)
            Shell.Go(new TaskEditViewModel(Shell, customer: client.Name));
    }

    [RelayCommand]
    private Task<bool> ShowMoney() => Shell.UnlockMoneyAsync();

    public override void MoneyChanged() => OnPropertyChanged(string.Empty);

    /// <summary>"R 4 500.00 owed, R 1 200.00 of it overdue"; empty when they owe nothing.</summary>
    public string Owed { get; private set; } = "";

    public bool IsOwing => Owed.Length > 0 && !Shell.MoneyIsLocked;

    /// <summary>The last reading; the tests wait for it.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    public override Task ShownAsync() => Reading = ReadAsync();

    // Who they are shows at once; their quotes and invoices are picked out away from the thread that draws the screen,
    // as every one on the phone is unlocked for that.
    private async Task ReadAsync()
    {
        Client = Services.Store.GetClient(clientId);
        OnPropertyChanged(string.Empty);
        if (Client is not { } client)
        {
            Say("This client is no longer on the PC.", problem: true);
            return;
        }
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        (People, Documents, Owed) = await Task.Run(() =>
        {
            IReadOnlyList<PersonRow> people = [.. ContactRules.Ordered(Services.Store.ListContacts().Where(p => p.ClientId == client.Id)).Select(p => new PersonRow(p))];
            var summary = ClientDirectory.Summarise(client, Services.Store.List(), [], [], today, Services.Store.ListClients());
            IReadOnlyList<DocumentRow> documents = [.. summary.Documents
                .OrderByDescending(d => d.Document.Date ?? DateOnly.MinValue).ThenByDescending(d => d.Updated)
                .Select(d => new DocumentRow(d, today) { OnClientPage = true })];
            var overdue = Receivables.Overdue(summary.Documents, today);
            var late = Money.ShowSum(summary.Documents.GroupBy(d => d.Document.Currency).Select(g => (Receivables.Overdue(g, today), g.Key)));
            return (people, documents, summary.Owed <= 0 ? ""
                : summary.OwedShown + " owed" + (overdue > 0 ? ", " + late + " of it overdue" : ""));
        });
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void Call() => Shell.Call(PhoneNumber);

    [RelayCommand]
    private void Mail() => Shell.WriteTo(ContactPerson.Length > 0 ? ContactPerson : Client?.Called, Email);

    [RelayCommand]
    private void OpenWebsite()
    {
        var site = Website.Contains("://", StringComparison.Ordinal) ? Website : "https://" + Website;
        if (Uri.TryCreate(site, UriKind.Absolute, out var link))
            Shell.OpenLink(link);
    }

    [RelayCommand]
    private void CallPerson(PersonRow row) => Shell.Call(row.PhoneNumber);

    [RelayCommand]
    private void MailPerson(PersonRow row) => Shell.WriteTo(row.Name, row.Email);

    [RelayCommand]
    private void OpenDocument(DocumentRow row) => Shell.Go(new DocumentViewModel(Shell, row.Stored.Id));
}

/// <summary>Someone at a client: their name and role, and their first number and address to call or mail.</summary>
public sealed record PersonRow(Person Person)
{
    public string Name => Person.Name;
    public string Role => Person.Role?.Trim() ?? "";
    public bool HasRole => Role.Length > 0;
    public string PhoneNumber => Person.Phones.FirstOrDefault()?.Value.Trim() ?? "";
    public bool HasPhone => PhoneNumber.Length > 0;
    public string Email => Person.Emails.FirstOrDefault()?.Value.Trim() ?? "";
    public bool HasEmail => Email.Length > 0;
}
