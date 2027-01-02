using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// A mailbox on another page than Mail: one client's mail on their page, and on My pages every inbox, a client's or a
/// project's. It lists what is on this PC a part at a time as it is scrolled, then asks the mail servers for older. Mail
/// is read, answered, archived and filed without leaving the page: the work is done by a <see cref="MailViewModel"/> of
/// its own, and a reply is written in a window of its own that the Mail page holds.
/// </summary>
public sealed partial class MailboxViewModel : ObservableObject, IDisposable
{
    private const int Step = 60; // rows read at a time
    private const int AskStep = 100; // the most asked of each folder on the servers, each time
    private const int Fill = 20; // fewer than this here, and the servers are asked without waiting for a scroll

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(250);

    private readonly AppServices services;
    private readonly DispatcherTimer typing = new() { Interval = Pause };
    private CancellationTokenSource? reading;
    private CancellationTokenSource? asking;
    private IReadOnlyList<MailSummary> beyond = []; // what the servers had that isn't on this PC
    private IReadOnlyList<MailSummary> shown = [];
    private int most = Step;
    private int asked;
    private bool allHere;
    private bool allThere;
    private bool letGo;

    public MailboxViewModel(AppServices services, MailScope scope)
    {
        this.services = services;
        Scope = scope;
        Mail = new MailViewModel(services, this);
        Sides = [.. Enum.GetValues<MailSide>().Select(s => new FilterChip(MailSides.Label(s), () => Side = s) { IsOn = s == MailSide.All })];
        Mail.PropertyChanged += MailSaid;
        typing.Tick += (_, _) => Typed();
        services.MailCheck.Checked += Arrived;
        services.MailChanged += ChangedElsewhere;
        Mail.Reload();
    }

    public MailScope Scope { get; }

    /// <summary>The list, the open mail and what can be done to them.</summary>
    public MailViewModel Mail { get; }

    public IReadOnlyList<FilterChip> Sides { get; }

    [ObservableProperty] public partial MailSide Side { get; set; }
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial string Heading { get; private set; } = "Mail";
    [ObservableProperty] public partial string EmptyText { get; private set; } = "";
    [ObservableProperty] public partial bool IsEmpty { get; private set; }

    /// <summary>The mail servers are being asked for older mail.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAskOlder))]
    public partial bool IsAsking { get; private set; }

    /// <summary>There is room for the open mail beside the list; otherwise it takes the list's place. Said by the view.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowList), nameof(ShowOpen), nameof(ShowBack), nameof(OverList), nameof(OverOpen))]
    public partial bool Beside { get; set; }

    public bool ShowList => Beside || !Mail.HasReader;
    public bool ShowOpen => Beside || Mail.HasReader;
    public bool ShowBack => !Beside && Mail.HasReader;

    /// <summary>What the small buttons over the list work on: several picked mails, when there is no place beside the list.</summary>
    public MailViewModel? OverList => !Beside && Mail.ShowMany ? Mail : null;

    /// <summary>What the small buttons over the open mail work on.</summary>
    public MailViewModel? OverOpen => Mail.ShowActions && (Beside || Mail.HasReader) ? Mail : null;

    /// <summary>On My pages: the choices of whose mail shows here, made as the menu opens.</summary>
    public Func<IReadOnlyList<MailMenuItem>>? Picks { get; init; }

    public bool CanPick => Picks is not null;

    /// <summary>What is picked now, such as "This project's mail".</summary>
    public string PickText { get; init; } = "";

    /// <summary>Opens a mail in the list's place; with room beside it, picking it does that already.</summary>
    internal void OpenInPlace(MailRowViewModel row)
    {
        if (!Beside)
            Mail.Select(row).Forget("Opening a mail");
    }

    /// <summary>Everything on this PC is listed and the servers may have older.</summary>
    public bool CanAskOlder => allHere && !allThere && !IsAsking && EveryFolder && !matcherEmpty && services.MailBeyond.CanAsk;

    /// <summary>A client's or a project's mail, in whichever folder it sits.</summary>
    internal bool EveryFolder => Scope.Kind != MailScopeKind.Inbox;

    /// <summary>The client whose mail this is, or whose project it is; null when there is none.</summary>
    public Client? Client { get; private set; }
    private Project? project;
    private bool matcherEmpty;

    /// <summary>Mail can be dropped on it, to file it under the project.</summary>
    public bool TakesDrops => Scope.Kind == MailScopeKind.Project && project is not null;

    [ObservableProperty] public partial bool IsDropTarget { get; set; }

    public bool CanWrite => Mail.Accounts.Count > 0 && (Client is null || Recipients.Of(Client).Count > 0);
    public string WriteTip => Client is { } client ? $"Write a mail to {client.Called}" : "Write a mail";

    /// <summary>Done once the mail is read, for tests and the screenshot tool.</summary>
    public Task Loaded { get; private set; } = Task.CompletedTask;

    /// <summary>Done once the servers have answered, for tests.</summary>
    public Task Asked { get; private set; } = Task.CompletedTask;

    partial void OnSideChanged(MailSide value)
    {
        for (var i = 0; i < Sides.Count; i++)
            Sides[i].IsOn = i == (int)value;
        most = Step;
        Load();
    }

    partial void OnSearchChanged(string value)
    {
        typing.Stop();
        typing.Start();
    }

    private void Typed()
    {
        typing.Stop();
        most = Step;
        Load();
    }

    private void MailSaid(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MailViewModel.ShowMany) or nameof(MailViewModel.ShowActions))
        {
            OnPropertyChanged(nameof(OverList));
            OnPropertyChanged(nameof(OverOpen));
        }
        if (e.PropertyName != nameof(MailViewModel.Reader))
            return;
        OnPropertyChanged(nameof(ShowList));
        OnPropertyChanged(nameof(ShowOpen));
        OnPropertyChanged(nameof(ShowBack));
    }

    private void Arrived() => Load();

    // Mail marked, moved or filed on another page: read again, once it has settled.
    private void ChangedElsewhere(MailViewModel by)
    {
        if (by != Mail)
            Load();
    }

    /// <summary>Reads the mail on this PC again, off the screen's thread, and shows it when it differs from what is listed.</summary>
    internal void Load()
    {
        if (letGo)
            return;
        reading?.Cancel();
        reading = new CancellationTokenSource();
        Loaded = ReadAsync(reading.Token);
        Loaded.Forget("Reading a mailbox");
    }

    private async Task ReadAsync(CancellationToken cancel)
    {
        var accounts = services.Store.ListMailAccounts();
        var scope = Find();
        var own = accounts.Select(a => a.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var (side, wanted) = (Side, most);
        bool Shows(MailSummary m) => MailSides.Keep(m, side, own) && words.All(w => MailSearch.Matches(m, w));
        IReadOnlyList<MailSummary> here;
        try
        {
            here = scope is null ? [] : await Task.Run(() => Read(accounts, scope, Shows, wanted, cancel), cancel);
        }
        catch (OperationCanceledException)
        {
            return; // read again since
        }
        if (cancel.IsCancellationRequested || letGo)
            return;
        allHere = here.Count < wanted;
        // Older mail from the servers only joins once all that is here shows, so none seems to be missing in between.
        IReadOnlyList<MailSummary> all = allHere && beyond.Count > 0 ? MailSearch.Newest([.. here, .. beyond.Where(Shows)]) : here;
        Say(all, words.Length > 0);
        if (!Same(all))
        {
            shown = all;
            Mail.ShowFound(all);
        }
        OnPropertyChanged(nameof(CanAskOlder));
        if (asked == 0 && CanAskOlder && all.Count < Fill && words.Length == 0 && side == MailSide.All)
            Ask();
    }

    private bool Same(IReadOnlyList<MailSummary> all) =>
        all.Count == shown.Count && all.Zip(shown).All(p => MailViewModel.Key(p.First) == MailViewModel.Key(p.Second) && p.First.Seen == p.Second.Seen
            && p.First.Flagged == p.Second.Flagged && p.First.Keywords.SequenceEqual(p.Second.Keywords)) && (all.Count > 0 || Mail.Messages.Count == 0);

    private IReadOnlyList<MailSummary> Read(IReadOnlyList<MailAccount> accounts, Func<MailSummary, bool> scope, Func<MailSummary, bool> shows, int wanted, CancellationToken cancel)
    {
        var folders = accounts.SelectMany(a => services.Store.ListMailFolders(a.Id)).ToList();
        if (Scope.Kind == MailScopeKind.Inbox)
            return [.. folders.Where(f => f.Role == FolderRole.Inbox)
                .SelectMany(f => services.Store.ListMailSummaries(f.AccountId, f.Path, wanted + 440))
                .Where(shows).OrderByDescending(m => m.Date).Take(wanted)];
        // Not what was thrown away, and not a mail still being written.
        var left = folders.Where(f => f.Role is FolderRole.Trash or FolderRole.Junk or FolderRole.Drafts).Select(f => (f.AccountId, f.Path)).ToHashSet();
        return MailSearch.Newest(services.Store.FindMail(accounts.Select(a => a.Id), m => scope(m) && shows(m) && !left.Contains((m.AccountId, m.Folder)), wanted, cancel: cancel));
    }

    // Who or what it is for, as stored now, and which mail is theirs; null when that is gone or can't be told.
    private Func<MailSummary, bool>? Find()
    {
        project = Scope.Kind == MailScopeKind.Project ? services.Projects.Get(Scope.Id!) : null;
        Client = (Scope.Kind == MailScopeKind.Client ? Scope.Id : project?.ClientId) is { } id ? services.Clients.Get(id) : null;
        OnPropertyChanged(nameof(TakesDrops));
        OnPropertyChanged(nameof(CanWrite));
        OnPropertyChanged(nameof(WriteTip));
        matcherEmpty = false;
        switch (Scope.Kind)
        {
            case MailScopeKind.Inbox:
                return _ => true;
            case MailScopeKind.Project:
                matcherEmpty = project is null;
                return project is null ? null : m => MailCategories.Has(m, MailProjects.Keyword(project.Id));
            default:
                var theirs = Client is null ? null : new ClientMail(Client);
                matcherEmpty = theirs is not { IsEmpty: false };
                return matcherEmpty ? null : theirs!.Matches;
        }
    }

    private void Say(IReadOnlyList<MailSummary> all, bool searched)
    {
        var name = Scope.Kind switch
        {
            MailScopeKind.Client => Client?.Called ?? "a client",
            MailScopeKind.Project => project?.Name ?? "a project",
            _ => "",
        };
        var unread = all.Count(m => !m.Seen);
        Heading = (name.Length == 0 ? "Mail inbox" : $"Mail, {name}") + (unread == 0 ? "" : $", {unread} unread");
        IsEmpty = all.Count == 0;
        EmptyText = Mail.Accounts.Count == 0 ? "No mailbox yet. Add one under Mail."
            : Scope.Kind == MailScopeKind.Project && project is null ? "This project is no longer in the app."
            : Scope.Kind == MailScopeKind.Client && Client is null ? "This client is no longer in the app."
            : matcherEmpty ? "This client has no email address or website yet, so their mail can't be told apart. Add one on the client."
            : searched ? "Nothing matches that search."
            : Side != MailSide.All ? MailSides.Empty(Side)
            : IsAsking ? "Asking the mail server…"
            : Scope.Kind switch
            {
                MailScopeKind.Project => "No mail filed under this project yet. Drag mail here, or right-click a mail and pick File under a project.",
                MailScopeKind.Client => "No mail to or from this client yet.",
                _ => "The inbox is empty.",
            };
    }

    /// <summary>The list was scrolled to its end: more of what is here, and after that what the servers have.</summary>
    public void More()
    {
        if (!allHere)
        {
            if (Loaded.IsCompleted)
            {
                most += Step * 2;
                Load();
            }
        }
        else if (CanAskOlder)
            Ask();
    }

    [RelayCommand]
    private void AskOlder() => More();

    private void Ask()
    {
        Asked = AskAsync();
        Asked.Forget("Asking the mail server for older mail");
    }

    private async Task AskAsync()
    {
        asked += AskStep;
        IsAsking = true;
        using var stop = new CancellationTokenSource();
        asking = stop;
        IReadOnlyList<MailSummary>? found;
        try
        {
            if (Scope.Kind == MailScopeKind.Project)
                found = await services.MailBeyond.MarkedAsync(MailProjects.Keyword(Scope.Id!), asked, stop.Token);
            else
            {
                var theirs = new ClientMail(Client!);
                found = await services.MailBeyond.WithAsync(MailAsks.Of(theirs), theirs.Matches, asked, stop.Token);
            }
        }
        finally
        {
            asking = null;
            IsAsking = false;
        }
        if (letGo)
            return;
        // Nothing more than last time: that is all there is. Not reached: the link stays, to try again.
        allThere = found is not null && found.Count <= beyond.Count;
        if (found is null)
            Mail.SetStatus("The mail server couldn't be reached, so only the mail on this PC shows.", true);
        else
            beyond = found;
        OnPropertyChanged(nameof(CanAskOlder));
        Load();
    }

    // What was done to mail from the servers holds here too, and isn't undone by an older answer.
    internal void Changed(IReadOnlyDictionary<(string, string, uint), MailSummary> now)
    {
        beyond = [.. beyond.Select(m => now.GetValueOrDefault(MailViewModel.Key(m), m))];
        shown = [.. shown.Select(m => now.GetValueOrDefault(MailViewModel.Key(m), m))];
        services.MailBeyond.Forget();
    }

    internal void Gone(IReadOnlySet<(string, string, uint)> gone)
    {
        beyond = [.. beyond.Where(m => !gone.Contains(MailViewModel.Key(m)))];
        shown = [.. shown.Where(m => !gone.Contains(MailViewModel.Key(m)))];
        services.MailBeyond.Forget();
    }

    /// <summary>On a project's mail, the menu line that takes a mail out of the project; the mail stays where it is.</summary>
    internal MailMenuItem? TakeOutItem(IReadOnlyList<MailSummary> mail) =>
        project is { } from ? new($"Take out of {from.Name}", async () =>
        {
            await Mail.SetCategory(MailProjects.Keyword(from.Id), false, mail);
            Load();
        }) { Icon = "Projects", Main = true } : null;

    /// <summary>Mail dropped on a project's mailbox is filed under the project; it stays in its folder.</summary>
    public async Task File(IReadOnlyList<MailSummary> mail)
    {
        if (project is not { } into)
            return;
        await Mail.SetCategory(MailProjects.Keyword(into.Id), true, mail);
        Load();
    }

    /// <summary>Closes the open mail, back to the list.</summary>
    [RelayCommand]
    private void Back()
    {
        Mail.Selection.Clear();
        Mail.Reader = null;
    }

    /// <summary>A new mail, to the client when it is theirs, in a window of its own. Nothing goes until Send is clicked.</summary>
    [RelayCommand]
    private void Write()
    {
        if (MailAccounts.ForEveryday(Mail.Accounts) is { } from)
            Mail.Compose(new OutgoingMail { AccountId = from.Id, To = Client is { } client ? Recipients.Of(client) : [] });
    }

    public void Dispose()
    {
        letGo = true;
        typing.Stop();
        services.MailCheck.Checked -= Arrived;
        services.MailChanged -= ChangedElsewhere;
        Mail.PropertyChanged -= MailSaid;
        reading?.Cancel();
        asking?.Cancel();
        Mail.Dispose();
    }
}
