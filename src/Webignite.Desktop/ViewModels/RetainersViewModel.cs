using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Retainers;
using Webignite.Core;

namespace Webignite.Desktop.ViewModels;

/// <summary>The Retainers module: clients billed the same every month, with the invoice drafted for you.</summary>
public partial class RetainersViewModel : ViewModelBase, IHasSpot, IRefreshable, IHoldsWork, IGoesBack
{
    public bool HoldsWork => Editor is not null || sending || renewals?.HoldsWork == true;

    public bool ReadyToClose() => !sending && Keep() is null;

    /// <summary>Showing domains and hosting (the old page of that name) in place of the retainers.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRetainers), nameof(Renewals), nameof(OffersXeroRepeating))]
    public partial bool IsRenewals { get; set; }

    public bool IsRetainers => !IsRenewals;

    /// <summary>From Xero's repeating invoices: on the retainers, while Xero is used.</summary>
    public bool OffersXeroRepeating => IsRetainers && services.UsesXero;

    private DomainsViewModel? renewals;

    /// <summary>Domains and hosting, built the first time they are asked for.</summary>
    public DomainsViewModel? Renewals => IsRenewals ? renewals ??= new DomainsViewModel(services) : null;

    partial void OnIsRenewalsChanged(bool value)
    {
        if (value)
            renewals?.Refresh();
        else
            Refresh();
    }

    [RelayCommand]
    private void ShowRetainers() => IsRenewals = false;

    [RelayCommand]
    private void ShowRenewals() => IsRenewals = true;

    private readonly AppServices services;

    public RetainersViewModel(AppServices services)
    {
        this.services = services;
        Refresh();
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public ObservableCollection<RetainerRowViewModel> Rows { get; } = [];

    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListing), nameof(CanGoBack))]
    public partial RetainerEditorViewModel? Editor { get; set; }

    public bool IsListing => Editor is null;

    // Back from a retainer being set up keeps it: saved when something was changed (staying open if it needs fixing).
    public bool CanGoBack => Editor is not null;

    public void GoBack() => Editor?.Leave();

    public string Spot => Editor is { } open ? "retainers/" + open.Spot : IsRenewals ? "renewals" : "retainers";

    public bool ShowSpot(string spot)
    {
        Editor?.Leave();
        if (Editor is not null)
            return false; // it has something to fix first
        IsRenewals = spot == "renewals";
        if (!spot.StartsWith("retainers/", StringComparison.Ordinal))
            return true;
        if (services.Store.GetRetainer(spot["retainers/".Length..]) is not { } retainer)
            return false;
        Edit(retainer);
        return true;
    }

    /// <summary>Before closing: saves the one being set up. Returns what is left to fix or save, or null.</summary>
    internal string? Keep()
    {
        Editor?.Leave();
        return Editor is not null ? "A recurring invoice has something to fix before it can be saved." : renewals?.Unsaved();
    }

    public bool IsEmpty => Rows.Count == 0;
    public bool HasMessage => Message.Length > 0;

    partial void OnMessageChanged(string value) => OnPropertyChanged(nameof(HasMessage));

    [RelayCommand]
    private void New() => Editor = new RetainerEditorViewModel(null, services, Closed);

    public void Edit(Retainer retainer) => Editor = new RetainerEditorViewModel(retainer, services, Closed);

    private void Closed(bool saved)
    {
        Editor = null;
        var drafted = saved ? services.Store.DraftRetainerInvoices(services.Settings.Documents, Today) : 0;
        Message = drafted switch
        {
            0 => "",
            1 => "Drafted 1 invoice. It is waiting under Invoices for you to check.",
            _ => $"Drafted {drafted} invoices. They are waiting under Invoices for you to check.",
        };
        Refresh();
    }

    /// <summary>Moves the next invoice to another day, this once; null puts it back on its usual day.</summary>
    public void MoveNext(Retainer shown, DateOnly month, DateOnly? to)
    {
        // Onto the retainer as it is stored now: it may have been changed or drafted since this was listed.
        if (services.Store.GetRetainer(shown.Id) is not { } now
            || RetainerSchedule.Next(now, services.Store.DraftsMade().Keys.ToHashSet(), Today)?.Month != month)
        {
            Refresh();
            return;
        }
        var day = to ?? RetainerSchedule.DateIn(now, month);
        if (day == RetainerSchedule.DateOf(now, month) || !RetainerSchedule.CanMoveTo(now, month, day, Today))
        {
            Refresh();
            return;
        }
        DateOnly? before = RetainerSchedule.IsMoved(now, month) ? RetainerSchedule.DateOf(now, month) : null;
        services.Store.SaveRetainer(RetainerSchedule.Move(now, month, day));
        services.Store.DraftRetainerInvoices(services.Settings.Documents, Today); // moved to today: it is due
        Message = day == Today ? $"Drafted the {RetainerSchedule.MonthName(month)} invoice for {now.ClientName}. Send now sends it." : "";
        Refresh();
        if (day == Today)
            return;
        services.OfferUndo($"Moved to {day:d MMM yyyy}: {now.ClientName}", () =>
        {
            if (services.Store.GetRetainer(now.Id) is { } latest)
                services.Store.SaveRetainer(RetainerSchedule.Move(latest, month, before));
            services.Store.DraftRetainerInvoices(services.Settings.Documents, Today);
            Refresh();
        });
    }

    private bool sending;

    /// <summary>
    /// The yes to Send now. A drafted invoice still waiting goes first; otherwise the next one is drafted today, in place
    /// of its own day. What would stop it is looked for before anything is drafted, so a stop leaves the schedule alone.
    /// </summary>
    public async Task SendNow(Retainer shown, DateOnly month, string? draftId)
    {
        if (sending)
            return;
        sending = true;
        try
        {
            if (services.Store.GetRetainer(shown.Id) is not { } now)
                return;
            var settings = services.Settings.Documents;
            var draft = draftId is null ? null : services.Documents.Get(draftId);
            var invoice = draft?.Document ?? services.Store.RetainerInvoices([(RetainerSchedule.Move(now, month, Today), month)], settings)[0];
            if (WhyNotSend(invoice) is { } why)
            {
                Message = why;
                return;
            }
            if (draftId is null)
                draft = services.Store.DraftRetainerNow(now.Id, month, settings, Today);
            else if (RetainerSchedule.Waiting(now, services.Store.DraftsMade(), services.Documents.Get)?.Draft.Id != draftId)
                draft = null;
            if (draft is null)
            {
                Message = "It was sent or changed meanwhile, so nothing was sent now. This is how it stands.";
                return;
            }
            Message = "";
            if (await services.Go.SendInvoice(draft) is { } said)
                Message = said;
        }
        finally
        {
            sending = false;
            Refresh();
        }
    }

    private string? WhyNotSend(Document invoice)
    {
        if (services.Drafts.InvoiceMailboxFor(invoice.CompanyId) is null)
            return MailDrafts.NoInvoiceMailbox;
        if (services.Go.IsWriting)
            return MailDrafts.AnotherOpen;
        if (DocumentEditorViewModel.ClientToCheck(services, invoice.Customer.Name) is { } check)
            return check;
        if (services.OwnBilling)
            return OwnDocumentMail.AddressFor(services, new StoredDocument { Id = "", Document = invoice }).To is null
                ? $"No email address is saved for {invoice.Customer.Name}. Add one on their page, then try again." : null;
        return services.XeroApiFor(invoice.CompanyId) is null ? "Connect Xero in Settings first."
            : services.Settings.Xero.AccountCode is null ? "Pick the sales account in Settings first." : null;
    }

    /// <summary>What Send now asks before it does anything: which invoice goes, and what happens to the schedule.</summary>
    internal (string Question, string Detail) AskToSend(Retainer retainer, DateOnly month, StoredDocument? draft, Document? planned, IReadOnlySet<string> drafted)
    {
        var name = RetainerSchedule.MonthName(month);
        // What the client is asked to pay: with VAT and in its own currency when the company that bills them has those.
        var invoice = draft?.Document ?? planned;
        var amount = Money.Show(invoice?.Total ?? retainer.MonthlyAmount, invoice?.Currency);
        var how = services.OwnBilling ? "It gets its number and is emailed" : "It is approved in Xero and emailed";
        var after = RetainerSchedule.Next(retainer, draft is null ? drafted.Append(RetainerSchedule.Key(retainer, month)).ToHashSet() : drafted, Today);
        var next = after is { } turn ? $" The next one is on {turn.Date:d MMM yyyy}." : "";
        // The mail goes without being shown first, so what would be said above it is said here.
        var from = services.Drafts.WithMailboxNote(invoice?.CompanyId, null) is { } note ? " " + note : "";
        return ($"Send {retainer.ClientName} the {name} invoice now?", (draft is not null
            ? $"{amount}. This is the draft waiting under Invoices. {how}.{next}"
            : $"{amount}, dated today. {how}, and it won't go again on {RetainerSchedule.DateOf(retainer, month):d MMM yyyy}.{next}") + from);
    }

    public void SetPaused(Retainer retainer, bool paused)
    {
        // As it is stored now: its lines or client may have been changed on the other PC since this was shown.
        if (services.Store.GetRetainer(retainer.Id) is { } now)
        {
            services.Store.SaveRetainer(RetainerSchedule.SetPaused(now, paused, Today));
            services.CatchUpNow();
        }
        Refresh();
    }

    /// <summary>The retainer's client, when they are one of the clients.</summary>
    public Webignite.Core.Clients.Client? ClientOf(Retainer retainer) => services.Clients.Find(retainer.ClientName);

    public void OpenClient(Retainer retainer)
    {
        if (ClientOf(retainer) is { } client)
            services.Go.Client(client);
    }

    public void Stop(Retainer retainer)
    {
        retainer = services.Store.GetRetainer(retainer.Id) ?? retainer;
        services.Store.DeleteRetainer(retainer.Id);
        Refresh();
        services.OfferUndo($"Stopped {retainer.Title} for {retainer.ClientName}. Drafted invoices stay", () =>
        {
            services.Store.SaveRetainer(retainer);
            services.CatchUpNow();
            Refresh();
        });
    }

    public void Refresh()
    {
        if (IsRenewals)
            renewals?.Refresh();
        var retainers = services.Store.ListRetainers();
        var runs = services.Store.DraftsMade();
        var drafted = runs.Keys.ToHashSet();
        Rows.Clear();
        var turns = retainers.Select(r => (Retainer: r, Next: RetainerSchedule.Next(r, drafted, Today))).ToList();
        var ahead = turns.Where(t => t.Next is not null).ToList();
        var planned = ahead.Zip(services.Store.RetainerInvoices([.. ahead.Select(t => (RetainerSchedule.Move(t.Retainer, t.Next!.Value.Month, Today), t.Next!.Value.Month))], services.Settings.Documents))
            .ToDictionary(p => p.First.Retainer.Id, p => p.Second);
        foreach (var (retainer, next) in turns)
        {
            var waiting = RetainerSchedule.Waiting(retainer, runs, services.Documents.Get);
            Rows.Add(new RetainerRowViewModel(retainer, next, waiting, planned.GetValueOrDefault(retainer.Id), drafted, Today, this));
        }
        var running = retainers.Count(r => !r.Paused);
        Summary = retainers.Count == 0
            ? "Set up a client who pays the same every month, and the invoice is drafted on its day for you to check and send."
            : $"{Money.Show(RetainerSchedule.MonthlyTotal(retainers, Today))} a month from {running} running retainer{(running == 1 ? "" : "s")}. Invoices are drafted on their day and wait under Invoices.";
        OnPropertyChanged(nameof(IsEmpty));
    }
}

public partial class RetainerRowViewModel(Retainer retainer, RetainerTurn? next, (DateOnly Month, StoredDocument Draft)? waiting,
    Document? planned, IReadOnlySet<string> drafted, DateOnly today, RetainersViewModel owner) : ViewModelBase
{
    public string Client => retainer.ClientName;
    public string Title => retainer.Title;
    public string Amount => Money.Show(retainer.MonthlyAmount);
    public bool IsPaused => retainer.Paused;
    public string Schedule => retainer.Paused
        ? "Paused"
        : next is not { } turn ? "Ended"
        : $"On the {Wording.DayOfMonth(retainer.DayOfMonth)} of the month"
            + (RetainerSchedule.IsMoved(retainer, turn.Month) ? $"  ·  moved from {RetainerSchedule.DateIn(retainer, turn.Month):d MMM}, this once" : "")
            + (waiting is { } w ? $"  ·  {RetainerSchedule.MonthName(w.Month)} is drafted, not sent" : "");

    /// <summary>The next invoice's day. Picking another moves that one only; Clear puts it back.</summary>
    public DateTime? NextDay
    {
        get => next?.Date.ToDateTime(TimeOnly.MinValue);
        set
        {
            if (next is { } turn && value != NextDay)
                owner.MoveNext(retainer, turn.Month, value is { } day ? DateOnly.FromDateTime(day) : null);
        }
    }

    public bool HasNext => next is not null;
    public DateTime Earliest => today.ToDateTime(TimeOnly.MinValue);
    public DateTime? Latest => next is { } turn ? RetainerSchedule.LatestFor(retainer, turn.Month)?.ToDateTime(TimeOnly.MinValue) : null;

    /// <summary>The draft still waiting, else the next invoice.</summary>
    public bool CanSend => waiting is not null || next is not null;

    private DateOnly SendMonth => waiting?.Month ?? next?.Month ?? today;
    private (string Question, string Detail) Ask => owner.AskToSend(retainer, SendMonth, waiting?.Draft, planned, drafted);
    public string SendQuestion => Ask.Question;
    public string SendDetail => Ask.Detail;

    [RelayCommand]
    private Task SendNow() => owner.SendNow(retainer, SendMonth, waiting?.Draft.Id);

    public string PauseLabel => retainer.Paused ? "Resume" : "Pause";

    [RelayCommand]
    private void Edit() => owner.Edit(retainer);

    [RelayCommand]
    private void TogglePause() => owner.SetPaused(retainer, !retainer.Paused);

    /// <summary>Open the client on its menu; shown only when the retainer's client is one of the clients.</summary>
    public bool HasClient { get; } = owner.ClientOf(retainer) is not null;

    [RelayCommand]
    private void OpenClient() => owner.OpenClient(retainer);

    [RelayCommand]
    private void Stop() => owner.Stop(retainer);
}

public sealed record StartChoice(string Label, int MonthsFromNow)
{
    public override string ToString() => Label;
}

/// <summary>Sets up or changes a retainer. Changes apply to invoices drafted from now on.</summary>
public partial class RetainerEditorViewModel : ViewModelBase
{
    private readonly AppServices services;
    private readonly Action<bool> close;
    private readonly Retainer? existing;
    internal string Spot => existing?.Id ?? "new";
    private readonly HashSet<string> draftsMade;
    private readonly DocumentSettings documentSettings;
    private bool ready, changed;

    public RetainerEditorViewModel(Retainer? existing, AppServices services, Action<bool> close)
    {
        this.existing = existing;
        this.services = services;
        this.close = close;
        // Read once: the preview below updates on every key.
        draftsMade = services.Store.DraftsMade().Keys.ToHashSet();
        documentSettings = services.Settings.Documents;
        ClientNames = ClientPicker.Names(services.Clients.List());
        StartChoices = [new("This month", 0), new("Next month", 1)];
        Start = StartChoices[0];
        if (existing is not null)
        {
            ClientName = existing.ClientName;
            RetainerTitle = existing.Title;
            Day = existing.DayOfMonth.ToString();
            Ends = existing.Ends?.ToDateTime(TimeOnly.MinValue);
            foreach (var line in existing.Lines)
                Lines.Add(LineRowViewModel.From(line, Recalculate));
        }
        if (Lines.Count == 0)
            Lines.Add(new LineRowViewModel(Recalculate) { Description = "Hosting, " + RetainerSchedule.MonthPlaceholder });
        Recalculate();
        ready = true;
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public string Heading => existing is null ? "New retainer" : "Change retainer";
    public bool IsNew => existing is null;
    public IReadOnlyList<string> ClientNames { get; }
    public IReadOnlyList<StartChoice> StartChoices { get; }
    public ObservableCollection<LineRowViewModel> Lines { get; } = [];
    public ObservableCollection<string> Problems { get; } = [];

    [ObservableProperty] public partial string ClientName { get; set; } = "";
    [ObservableProperty] public partial string RetainerTitle { get; set; } = "";
    [ObservableProperty] public partial string Day { get; set; } = "1";
    [ObservableProperty] public partial StartChoice Start { get; set; }
    /// <summary>The last month it is invoiced in; empty for one that goes on. Cleared or moved on, one that ended starts again.</summary>
    [ObservableProperty] public partial DateTime? Ends { get; set; }
    [ObservableProperty] public partial string Total { get; set; } = "";
    [ObservableProperty] public partial string Preview { get; set; } = "";

    public bool HasProblems => Problems.Count > 0;

    partial void OnClientNameChanged(string value) => Recalculate();
    partial void OnRetainerTitleChanged(string value) => Recalculate();
    partial void OnDayChanged(string value) => Recalculate();
    partial void OnEndsChanged(DateTime? value) => Recalculate();
    partial void OnStartChanged(StartChoice value) => Recalculate();

    [RelayCommand]
    private void AddLine()
    {
        Lines.Add(new LineRowViewModel(Recalculate));
        Recalculate();
    }

    [RelayCommand]
    private void RemoveLine(LineRowViewModel row)
    {
        Lines.Remove(row);
        if (Lines.Count == 0)
            Lines.Add(new LineRowViewModel(Recalculate));
        Recalculate();
    }

    private Retainer Build(Retainer? now = null) => RetainerSchedule.WithEnd(RetainerSchedule.SetDay(now ?? existing ?? new Retainer
    {
        Id = Retainer.NewId(),
        ClientName = "",
        Title = "",
        Lines = [],
        Starts = Dates.MonthStart(Today).AddMonths(Start?.MonthsFromNow ?? 0),
        Created = DateTimeOffset.UtcNow,
    }, int.TryParse(Day.Trim(), out var day) ? day : 0, Today) with
    {
        ClientName = ClientName.Trim(),
        Title = RetainerTitle.Trim(),
        Lines = Lines.Select(row => row.ToLine()).OfType<Line>().ToList(),
    }, Ends is { } ends ? DateOnly.FromDateTime(ends) : null, Today);

    private void Recalculate()
    {
        if (StartChoices is null)
            return;
        changed |= ready;
        var retainer = Build();
        Total = $"{Money.Show(retainer.MonthlyAmount)} a month";
        var next = RetainerSchedule.Next(retainer, draftsMade, Today);
        Preview = next is var (month, date) && RetainerSchedule.Check(retainer).Count == 0
            ? $"Next draft dated {date:d MMM yyyy}, reference \"{RetainerSchedule.InvoiceFor(retainer, month, documentSettings).Reference}\"."
              + (date <= Today ? " That day has passed, so it is drafted as soon as you save." : "")
            : "";
    }

    [RelayCommand]
    private void Save()
    {
        // Onto the retainer as it is stored now: it may have been paused or billed since this opened.
        var retainer = Build(existing is null ? null : services.Store.GetRetainer(existing.Id));
        Problems.Clear();
        foreach (var problem in RetainerSchedule.Check(retainer))
            Problems.Add(problem);
        OnPropertyChanged(nameof(HasProblems));
        if (Problems.Count > 0)
            return;
        services.Store.SaveRetainer(retainer);
        close(true);
    }

    [RelayCommand]
    private void Cancel() => close(false);

    /// <summary>The back arrow: saves what was changed, as Save does (staying open while it needs fixing), or just goes back.</summary>
    internal void Leave()
    {
        if (changed)
            Save();
        else
            Cancel();
    }
}
