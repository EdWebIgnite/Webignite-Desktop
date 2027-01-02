using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Core.Notes;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Everything with a client by date, newest first: mail, quotes, invoices, payments, meetings and notes. Read off the
/// screen's thread and a part at a time, and only while its place on the client's page is open. The rules are in
/// <see cref="ClientTimeline"/>.
/// </summary>
public sealed partial class ClientTimelineViewModel : ObservableObject, IDisposable
{
    private const int Step = 30;
    private const int FromServers = 100;
    private const int YearsBack = 5;

    private readonly AppServices services;
    private readonly string clientId;
    private readonly Action<object?> open;
    private CancellationTokenSource? reading;
    private CancellationTokenSource? asking;
    private IReadOnlyList<MailSummary> beyond = []; // what the mail servers had that isn't on this PC
    private ClientMomentKind kind;
    private int most = Step;
    private bool letGo;

    public ClientTimelineViewModel(AppServices services, string clientId, Action<object?> open)
    {
        this.services = services;
        this.clientId = clientId;
        this.open = open;
        Kinds = [.. Enum.GetValues<ClientMomentKind>().Select(k => new FilterChip(ClientTimeline.Label(k), () => Pick(k)) { IsOn = k == kind })];
        Load();
        Asked = AskAsync();
        Asked.Forget("Asking the mail server for a client's mail");
    }

    public IReadOnlyList<FilterChip> Kinds { get; }

    /// <summary>The moments, each month's under a heading of its own (<see cref="ClientMomentHeading"/>).</summary>
    public ObservableCollection<object> Rows { get; } = [];

    [ObservableProperty] public partial bool IsEmpty { get; private set; }
    [ObservableProperty] public partial string EmptyText { get; private set; } = "";
    [ObservableProperty] public partial bool HasMore { get; private set; }

    /// <summary>Done once the list is read, for tests and the screenshot tool.</summary>
    public Task Loaded { get; private set; } = Task.CompletedTask;

    /// <summary>Done once the mail servers have answered, for tests.</summary>
    public Task Asked { get; }

    private void Pick(ClientMomentKind picked)
    {
        kind = picked;
        most = Step;
        for (var i = 0; i < Kinds.Count; i++)
            Kinds[i].IsOn = i == (int)picked;
        Load();
    }

    [RelayCommand]
    private void ShowMore()
    {
        most += Step * 2;
        Load();
    }

    internal void Load()
    {
        if (letGo)
            return;
        reading?.Cancel();
        reading = new CancellationTokenSource();
        Loaded = ReadAsync(reading.Token);
        Loaded.Forget("Reading a client's timeline");
    }

    private async Task ReadAsync(CancellationToken cancel)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var (wanted, of) = (most, kind);
        IReadOnlyList<ClientMoment> found;
        try
        {
            // One more than shows, to know whether there is more.
            found = await Task.Run(() => services.Clients.Get(clientId) is { } client ? ClientTimeline.Of(Read(client, today, wanted + 1, cancel), of, wanted + 1) : [], cancel);
        }
        catch (OperationCanceledException)
        {
            return; // read again since
        }
        if (cancel.IsCancellationRequested || letGo)
            return;
        Rows.Clear();
        var heading = "";
        foreach (var moment in found.Take(wanted))
        {
            var now = ClientTimeline.Heading(moment.Day, today, CultureInfo.CurrentCulture);
            if (now != heading)
                Rows.Add(new ClientMomentHeading(heading = now));
            Rows.Add(new ClientMomentRow(moment, today, open));
        }
        HasMore = found.Count > wanted;
        IsEmpty = found.Count == 0;
        EmptyText = ClientTimeline.Empty(of);
    }

    private ClientTimelineInput Read(Client client, DateOnly today, int wanted, CancellationToken cancel)
    {
        var summary = ClientDirectory.Summarise(client, services.Documents.List(), [], services.Store.ListEvents(today.AddYears(-YearsBack), today.AddYears(1)), DateOnly.MinValue, services.Clients.List());
        cancel.ThrowIfCancellationRequested();
        return new ClientTimelineInput
        {
            Today = today, Mail = Mail(client, wanted, cancel), Documents = summary.Documents, Events = summary.UpcomingEvents, Log = client.Log,
            Notes = [.. NoteRules.In(services.Notes.List(), NotePlace.Client, clientId: client.Id)],
        };
    }

    private IReadOnlyList<GlanceMail> Mail(Client client, int wanted, CancellationToken cancel)
    {
        var theirs = new ClientMail(client);
        if (theirs.IsEmpty)
            return [];
        var accounts = services.Store.ListMailAccounts().Select(a => a.Id).ToList();
        var folders = accounts.SelectMany(services.Store.ListMailFolders).ToDictionary(f => (f.AccountId, f.Path), f => f.Role);
        bool Left(MailSummary m) => folders.GetValueOrDefault((m.AccountId, m.Folder)) is FolderRole.Trash or FolderRole.Junk or FolderRole.Drafts;
        var here = services.Store.FindMail(accounts, m => theirs.Matches(m) && !Left(m), wanted, cancel: cancel);
        return [.. MailSearch.Newest([.. here, .. beyond.Where(m => !Left(m))]).Take(wanted)
            .Select(m => new GlanceMail(m, MailFolders.IsOutgoing(folders.GetValueOrDefault((m.AccountId, m.Folder)))))];
    }

    // What is here shows at once; what only the mail servers have joins it when they answer.
    private async Task AskAsync()
    {
        if (!services.MailBeyond.CanAsk || services.Clients.Get(clientId) is not { } client || new ClientMail(client) is not { IsEmpty: false } theirs)
            return;
        using var stop = new CancellationTokenSource();
        asking = stop;
        IReadOnlyList<MailSummary>? found;
        try
        {
            found = await services.MailBeyond.WithAsync(MailAsks.Of(theirs), theirs.Matches, FromServers, stop.Token);
        }
        finally
        {
            asking = null;
        }
        if (letGo || found is not { Count: > 0 })
            return;
        beyond = found;
        Load();
    }

    public void Dispose()
    {
        letGo = true;
        reading?.Cancel();
        asking?.Cancel();
    }
}

/// <summary>A month's heading on the client timeline.</summary>
public sealed record ClientMomentHeading(string Text);

/// <summary>A line of the client timeline; a click opens what it is.</summary>
public sealed partial class ClientMomentRow(ClientMoment moment, DateOnly today, Action<object?> open)
{
    public string Title => moment.Title;
    public string Detail => moment.At is { } at ? $"{moment.Detail}  ·  {at.ToString("HH:mm", CultureInfo.CurrentCulture)}" : moment.Detail;
    public bool Late => moment.Late;
    public bool CanOpen => moment.Opens is not null;
    public string Day => moment.Day.ToString(moment.Day.Year == today.Year ? "ddd d MMM" : "d MMM yyyy", CultureInfo.CurrentCulture);

    public string Icon => moment.Kind switch
    {
        ClientMomentKind.Mail => "Mail",
        ClientMomentKind.Quotes => "Quotes",
        ClientMomentKind.Invoices => "Invoices",
        ClientMomentKind.Meetings => "Calendar",
        _ => "Notes",
    };

    [RelayCommand]
    private void Open() => open(moment.Opens);
}
