using System.Collections.ObjectModel;
using Webignite.Core.Calendar;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Tasks;
using Webignite.Core.Backups;
using Webignite.Core.Mail;
using Webignite.Core.Overview;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;

namespace Webignite.Desktop.ViewModels;

public sealed partial class OverviewViewModel : ViewModelBase, IRefreshable, IHoldsWork, IDisposable
{
    private readonly AppServices services;

    public OverviewViewModel(AppServices services)
    {
        this.services = services;
        Approvals = new ApprovalsViewModel(services);
        DiaryPart = new OverviewDiaryPart(services, () => { });
        services.RepliesChanged += Refresh;
        services.Sweep.Changed += ShowSweep;
        services.MorningSweep.Changed += ShowSweep;
        services.FridayReconcile.Changed += ShowSweep;
        services.MonthEnd.Changed += ShowSweep;
        services.Contacts.Changed += ShowTouch;
        services.Proposals.Changed += ShowProposals;
        // The person's own widgets are only built when there are some, so a plain Overview starts as light as before.
        if (services.Settings.OverviewBoard is { Widgets.Count: > 0 })
            Board = new MyPagesViewModel(services, home: true);
        Refresh();
    }

    public void Dispose()
    {
        services.RepliesChanged -= Refresh;
        services.Sweep.Changed -= ShowSweep;
        services.MorningSweep.Changed -= ShowSweep;
        services.FridayReconcile.Changed -= ShowSweep;
        services.MonthEnd.Changed -= ShowSweep;
        services.Contacts.Changed -= ShowTouch;
        services.Proposals.Changed -= ShowProposals;
        Board?.Keep();
        Board?.Dispose();
    }

    // Overview is the person's to arrange: any of its own parts can be taken off, and widgets of their own (the
    // same ones My pages has) put under what is left.

    /// <summary>A note being typed into one of the person's widgets, or an appointment being added or changed, keeps the page from being let go.</summary>
    public bool HoldsWork => Board?.HoldsWork == true || HasAppointmentTyped;

    /// <summary>The add or change appointment form has something typed that isn't saved.</summary>
    internal bool HasAppointmentTyped => DiaryPart.Editor?.HasTyping == true;

    private Webignite.Core.Layout.OverviewParts Parts => services.Settings.OverviewParts;

    public bool ShowFigures => Parts.Figures;

    /// <summary>Draft today's summary and Draft the weekly agenda: off until switched on in Settings, Reminders and sweeps.</summary>
    public bool ShowBriefs => Parts.Figures && services.Settings.Briefs;

    /// <summary>The diaries on this page: the days ahead, and adding or changing an appointment.</summary>
    public OverviewDiaryPart DiaryPart { get; }


    internal Navigator Go => services.Go;

    /// <summary>A click on one of the sweep's finds: opens where it lives.</summary>
    public void OpenAlert(Webignite.Core.Alerts.SweepAlert alert) => services.Go.Alert(alert);

    /// <summary>A double-click on one of Today's items: opens what it is about, or the diary at today.</summary>
    public void OpenAgenda(AgendaItemViewModel item) => AgendaLinks.Open(services, item.Item);

    /// <summary>The Needs you card shows while it is switched on, with a line saying so when nothing needs you.</summary>
    public bool ShowNeedsYou => Parts.NeedsYou;
    public bool ShowToday => Parts.Today;
    public bool FiguresOn => Parts.Figures;
    public bool NeedsYouOn => Parts.NeedsYou;
    public bool TodayOn => Parts.Today;

    /// <summary>The person's own widgets, under Overview's parts; null until they add one.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    [CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(HasBoard), nameof(NoBoard))]
    public partial MyPagesViewModel? Board { get; private set; }

    public bool HasBoard => Board is not null;
    public bool NoBoard => Board is null;

    private void KeepParts(Webignite.Core.Layout.OverviewParts parts)
    {
        services.Settings.OverviewParts = parts;
        foreach (var name in new[] { nameof(ShowFigures), nameof(ShowBriefs), nameof(ShowNeedsYou), nameof(ShowToday), nameof(FiguresOn), nameof(NeedsYouOn), nameof(TodayOn) })
            OnPropertyChanged(name);
    }

    [RelayCommand]
    private void ToggleFigures() => KeepParts(Parts with { Figures = !Parts.Figures });

    [RelayCommand]
    private void ToggleNeedsYou() => KeepParts(Parts with { NeedsYou = !Parts.NeedsYou });

    [RelayCommand]
    private void ToggleToday() => KeepParts(Parts with { Today = !Parts.Today });

    /// <summary>Starts the person's own part of the page, ready to add the first widget to.</summary>
    [RelayCommand]
    private void AddWidgets()
    {
        Board ??= new MyPagesViewModel(services, home: true);
        Board.IsEditing = true;
    }

    public string Greeting
    {
        get
        {
            var hour = DateTime.Now.Hour;
            return hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening";
        }
    }

    public string TodayText => DateTime.Today.ToString("dddd, d MMMM");

    /// <summary>Today as shown, in order of the day: the first few until asked for all, so a long day isn't drawn row by row.</summary>
    public ObservableCollection<AgendaItemViewModel> Today { get; } = [];

    private const int TodayFirstShown = 12;
    private FirstFewList<AgendaItemViewModel>? todayRows;

    /// <summary>Show more and Show fewer under Today.</summary>
    public FirstFewList<AgendaItemViewModel> TodayRows => todayRows ??= new(Today, TodayFirstShown);

    /// <summary>How many Needs you lines show before "Show more": the most pressing come first.</summary>
    private const int FirstShown = 6;

    private List<SummaryLineViewModel> allSummary = [];
    private bool showAllSummary;

    /// <summary>The morning summary as shown: what needs doing, then what's good to know, the first few until asked for all.</summary>
    public ObservableCollection<SummaryLineViewModel> Summary { get; } = [];
    public bool HasSummary => Summary.Count > 0;

    /// <summary>"Show 7 more" under Needs you, or "Show fewer"; empty when everything fits.</summary>
    public string MoreSummaryText => allSummary.Count <= FirstShown ? "" : showAllSummary ? "Show fewer" : $"Show {allSummary.Count - FirstShown} more";
    public bool HasMoreSummary => MoreSummaryText.Length > 0;

    [RelayCommand]
    private void ToggleSummary()
    {
        showAllSummary = !showAllSummary;
        ShowSummary();
    }

    private void ShowSummary()
    {
        Summary.Clear();
        foreach (var line in showAllSummary ? allSummary : allSummary.Take(FirstShown))
            Summary.Add(line);
        OnPropertyChanged(nameof(HasSummary));
        OnPropertyChanged(nameof(ShowNeedsYou));
        OnPropertyChanged(nameof(MoreSummaryText));
        OnPropertyChanged(nameof(HasMoreSummary));
    }
    public bool TodayIsEmpty => Today.Count == 0;
    public string OverdueText { get; private set; } = "";
    public bool HasOverdue => OverdueText.Length > 0;
    public string Owed { get; private set; } = "";
    public string Overdue { get; private set; } = "";
    public string QuotesOut { get; private set; } = "";
    public string PaymentsText { get; private set; } = "";

    /// <summary>What each figure is made of, e.g. "2 invoices, the oldest 14 days late."</summary>
    public string OwedLine { get; private set; } = "";
    public string OverdueLine { get; private set; } = "";
    public string QuotesLine { get; private set; } = "";

    /// <summary>What Webignite owes suppliers, from the bills in Xero, under the figure owed to you.</summary>
    public string BillsLine { get; private set; } = "";
    public bool HasBillsLine => BillsLine.Length > 0;

    /// <summary>Money received this month so far, from the Money page.</summary>
    public string CameIn { get; private set; } = "";

    /// <summary>"R 2 800.00 more than by 3 Oct.", or a plain line when there is nothing to compare.</summary>
    public string CameInLine { get; private set; } = "";

    /// <summary>Received in each of the last six months, this one so far last, for the trend line.</summary>
    public IReadOnlyList<double> CameInTrend { get; private set; } = [];
    public bool XeroConnected => services.XeroApi is not null;

    /// <summary>Set by the main window: reads payments from Xero now.</summary>
    public Func<Task>? CheckPayments { get; set; }

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial bool CheckingPayments { get; set; }

    [RelayCommand]
    private async Task CheckPaymentsNow()
    {
        if (CheckPayments is null || CheckingPayments)
            return;
        CheckingPayments = true;
        try
        {
            await CheckPayments();
        }
        finally
        {
            CheckingPayments = false;
        }
    }

    /// <summary>What is waiting to be approved or emailed: a card at the top, there only while something waits.</summary>
    public ApprovalsViewModel Approvals { get; }

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial string BriefMessage { get; private set; } = "";

    /// <summary>What Claude and ChatGPT prepared, each to Confirm or Decline.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    [CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(HasProposals), nameof(ProposalsCard))]
    public partial IReadOnlyList<ProposalWaitingRow> Proposals { get; private set; } = [];

    public bool HasProposals => Proposals.Count > 0;

    /// <summary>
    /// The page itself while something waits, else nothing, so the card is only built when it has something to show
    /// (most days it has not, and a card's parts cost memory at start even when hidden).
    /// </summary>
    public OverviewViewModel? ProposalsCard => HasProposals ? this : null;

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    [CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(ProposalsWritingElsewhere))]
    public partial string ProposalsMessage { get; private set; } = "";

    /// <summary>A mail couldn't open because another is being written: Show that mail goes to it.</summary>
    public bool ProposalsWritingElsewhere => ProposalsMessage == MailDrafts.AnotherOpen;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ShowWriting()
    {
        ProposalsMessage = "";
        services.Go.ShowWriting();
    }

    // Confirmed or declined here or in Mail's From Claude and ChatGPT, or just prepared: both show the same ones.
    private void ShowProposals() =>
        Proposals = [.. services.Proposals.Waiting.OrderBy(p => p.Created).Take(8).Select(p => new ProposalWaitingRow(p, this))];

    /// <summary>What a proposed meeting move tells the guests, or null (<see cref="Webignite.Core.Calendar.DiaryProposals.GuestsTold"/>).</summary>
    internal string? GuestsTold(Webignite.Core.Assistants.AssistantProposal proposal) =>
        proposal.Kind == Webignite.Core.Assistants.ProposalKind.MoveMeeting && proposal.EventId is { } id && services.Store.GetEvent(id) is { } meeting
            ? Webignite.Core.Calendar.DiaryProposals.GuestsTold(meeting) : null;

    internal async Task Confirm(Webignite.Core.Assistants.AssistantProposal proposal)
    {
        ProposalsMessage = await services.Proposals.ConfirmAsync(proposal) ?? "";
        Refresh();
    }

    internal void Decline(Webignite.Core.Assistants.AssistantProposal proposal)
    {
        services.Proposals.Decline(proposal, Refresh);
        Refresh();
    }

    /// <summary>Today's summary, drafted in Mail from what is in the app: done today, tomorrow, decisions.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void DraftSummary() =>
        BriefMessage = BriefDrafts.Open(services, Webignite.Core.Overview.Briefs.Daily(BriefDrafts.Facts(services), services.Me().Name),
            "Today's summary, written from what is in Ignis. Read it through and add anything it can't know.") ?? "Today's summary is open in Mail.";

    /// <summary>The agenda for the next weekly call (Monday), drafted in Mail.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void DraftAgenda()
    {
        var facts = BriefDrafts.Facts(services);
        BriefMessage = BriefDrafts.Open(services, Webignite.Core.Overview.Briefs.Weekly(facts, services.Me().Name, BriefDrafts.NextCall(facts.Today)),
            "The agenda for the weekly call, written from what is in Ignis. Add anything else to talk about.") ?? "The weekly agenda is open in Mail.";
    }

    /// <summary>What the sweep found, the first few (urgent first); empty when nothing needs doing.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    [CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(HasSweep))]
    public partial IReadOnlyList<Webignite.Core.Alerts.SweepAlert> SweepRows { get; private set; } = [];

    public bool HasSweep => SweepRows.Count > 0;

    /// <summary>"Swept at 12:00. 2 more not shown."</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial string SweepLine { get; private set; } = "";

    /// <summary>How many of the sweep's finds are listed.</summary>
    public const int SweepShown = 5;

    /// <summary>"Your morning: Sorted 23 mails…", one line from today's morning sweep, opening My day; empty when it hasn't run today.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    [CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(HasMorning))]
    public partial string MorningLine { get; private set; } = "";

    public bool HasMorning => MorningLine.Length > 0;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void OpenMorning() => services.Go.MyTasks();

    /// <summary>"Your Friday reconcile: 34 spends this week…", one line from the week's reconcile, opening My day; empty when it isn't showing.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    [CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(HasFriday))]
    public partial string FridayLine { get; private set; } = "";

    public bool HasFriday => FridayLine.Length > 0;

    /// <summary>"Your month-end for November: Packs ready…", one line from the month-end, opening My day; empty when it isn't showing.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    [CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(HasMonthEnd))]
    public partial string MonthEndLine { get; private set; } = "";

    public bool HasMonthEnd => MonthEndLine.Length > 0;

    private void ShowSweep()
    {
        var monthEnd = services.Settings.MonthEndResult;
        // The Friday reconcile and the month-end are personal assistant tools: no line for them while those are off.
        var pa = services.Settings.PaTools;
        MonthEndLine = pa && MonthEndRunner.Shows(monthEnd)
            ? $"Your month-end for {monthEnd.Month.ToString("MMMM", System.Globalization.CultureInfo.CurrentCulture)}: "
                + string.Join(". ", Webignite.Core.Alerts.MonthEndLines.All(monthEnd, services.Settings.Cards, services.Settings.Companies).Take(3)) + "." : "";
        var friday = services.Settings.Friday;
        FridayLine = pa && FridayReconciler.Shows(friday, DateOnly.FromDateTime(DateTime.Today))
            ? "Your Friday reconcile: " + string.Join(". ", Webignite.Core.Alerts.FridayLines.All(friday, services.Settings.Cards).Take(4)) + "." : "";
        var morning = services.Settings.Morning;
        var lines = Webignite.Core.Alerts.MorningLines.All(morning);
        MorningLine = morning.Day == DateOnly.FromDateTime(DateTime.Today) && !morning.Dismissed && lines.Count > 0
            ? "Your morning: " + string.Join(". ", lines) + "." : "";
        var found = services.Settings.SweepFound;
        SweepRows = [.. found.Alerts.Take(SweepShown)];
        var more = found.Alerts.Count - SweepRows.Count;
        SweepLine = (found.At.Ticks > 0 ? $"Swept at {found.At.ToLocalTime():HH:mm}." : "Not swept yet today.")
            + (more > 0 ? $" {more} more not shown." : "");
    }

    /// <summary>Haven't been in touch, made only when someone is due (<see cref="KeepInTouch"/>); null otherwise.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial OverviewTouchCard? TouchCard { get; private set; }

    /// <summary>The look for who is due, which reads a year of mail, so it isn't done on the screen's thread. The newest look counts.</summary>
    public Task TouchLook { get; private set; } = Task.CompletedTask;

    private int touchLook;

    private void ShowTouch()
    {
        TouchLook = LookAsync(++touchLook);
        TouchLook.Forget("Working out who to keep in touch with");

        async Task LookAsync(int look)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var due = await Task.Run(() => KeepInTouch.Find(services, today));
            if (look == touchLook)
                TouchCard = due.Count == 0 ? null : new OverviewTouchCard(services, due, ShowTouch);
        }
    }

    public void Refresh()
    {
        Board?.Refresh();
        ShowSweep();
        ShowTouch();
        ShowProposals();
        Approvals.Refresh();
        var today = DateOnly.FromDateTime(DateTime.Today);
        DiaryPart.Refresh();
        services.Store.RaiseAutomaticTasks(services.Settings.Tasks, today);
        var tasks = services.Store.ListTasks();
        var documents = services.Documents.List();
        // The headline figures: money past its date, quotes waiting, project tasks overdue, mail needing a decision.
        FillFigures(documents, today);

        // Overview hears of a change through RepliesChanged, so the list needs nothing more from the item cleared.
        TodayRows.Set(TodayList.Items(services, () => { }));
        var overdueTasks = tasks.Count(t => TaskGroups.Of(t, today) == TaskGroup.Overdue);
        OverdueText = overdueTasks switch { 0 => "", 1 => "1 overdue task", _ => $"{overdueTasks} overdue tasks" };

        Owed = Money.ShowSum(documents, Receivables.Outstanding);
        Overdue = Money.ShowSum(documents.Where(d => Receivables.IsOverdue(d, today)), Receivables.Outstanding);
        QuotesOut = Money.ShowSum(documents.Where(d => Receivables.IsOpenQuote(d, today)), d => d.Document.Total ?? 0);
        OwedLine = OverviewCards.Owed(documents);
        OverdueLine = OverviewCards.Overdue(documents, today);
        QuotesLine = OverviewCards.QuotesOut(documents, today);
        var bills = services.XeroBills.State;
        BillsLine = bills.Read is null ? ""
            : Bills.DueWithin(bills.Open, today, 7) is > 0 and var soon ? $"You owe {Money.Show(soon)} in bills due this week. " + Bills.Summary(bills.Open, today)
            : Bills.Summary(bills.Open, today);

        var (entries, currency) = Webignite.Core.Finance.MoneyCurrency.Together(services.Store.ListEntries(Dates.MonthStart(today).AddMonths(-5), today), services.Settings.Companies);
        CameIn = Money.Show(Trends.ReceivedThisMonth(entries, today), currency);
        CameInLine = Trends.AgainstLastMonth(entries, today, currency) ?? "Add money received under Money to see it here.";
        CameInTrend = Trends.ReceivedByMonth(entries, today).Select(m => (double)m).ToList();
        PaymentsText = services.Payments.LastRun is { } checkedAt
            ? $"Payments from Xero, checked at {checkedAt.ToLocalTime():HH:mm}."
            : !services.UsesXero ? "Payments are recorded in Ignis."
            : services.XeroApi is null ? "Connect Xero to see payments." : "Checking Xero for payments.";

        allSummary = [.. MorningSummary.Build(Summaries.Input(services, today, documents))
            // What waits to be approved has its own card at the top of this page.
            .Where(line => line.Target != SummaryTarget.Approvals).Select(line => new SummaryLineViewModel(line, services))];
        ShowSummary();

        OnPropertyChanged(string.Empty);
    }
}

/// <summary>One summary line; clicking it opens the page it's about, or drafts the reminder or follow-up.</summary>
public sealed partial class SummaryLineViewModel(SummaryLine line, AppServices services) : ViewModelBase
{
    public string Text => line.Text;
    public bool Problem => line.Problem;

    /// <summary>A mail waiting on a reply can be waved off: not everything needs one.</summary>
    public bool CanWaveOff => line.Target == SummaryTarget.Mail && line.Mail is not null;

    [RelayCommand]
    private void NoReplyNeeded()
    {
        if (line.Mail is { } mail)
            services.NoReplyNeeded(mail);
    }

    /// <summary>Takes the line off Needs you: some clients are never chased, and that is fine.</summary>
    [RelayCommand]
    private void Dismiss() => services.DismissFromNeedsYou(line);

    /// <summary>The one way off the list each line has: a mail waiting on a reply needs none, anything else is dismissed.</summary>
    public string WaveOffLabel => CanWaveOff ? "No reply needed" : "Dismiss";
    public string WaveOffTip => CanWaveOff ? "Takes it off this list. It comes back if they write again."
        : line.Problem ? "Takes it off this list. It comes back after a week if it is still a problem." : "Takes it off this list for good.";

    [RelayCommand]
    private void WaveOff()
    {
        if (CanWaveOff)
            NoReplyNeeded();
        else
            Dismiss();
    }

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    public partial bool Busy { get; set; }

    public string Action => line.Target switch
    {
        SummaryTarget.Chase => line.Chase!.Kind == Webignite.Core.Documents.ChaseKind.Reminder ? "Draft reminder" : "Draft follow-up",
        SummaryTarget.Statement => "Draft statement",
        SummaryTarget.Mail => "Open mail",
        SummaryTarget.Approvals => "Review",
        SummaryTarget.Invoices => "Invoices",
        SummaryTarget.Renewals => "Renewals",
        SummaryTarget.Money => "Money",
        SummaryTarget.Clients => line.Client is null ? "Clients" : "Open client",
        SummaryTarget.SiteCheck => "Site check",
        _ => "Settings",
    };

    [RelayCommand]
    private async Task Open()
    {
        if (line.Target == SummaryTarget.Clients && line.Client is { } client)
        {
            services.Go.Client(client);
            return;
        }
        if (line.Target is not (SummaryTarget.Chase or SummaryTarget.Statement))
        {
            services.Go.Summary(line.Target, line.Mail);
            return;
        }
        Busy = true;
        try
        {
            var (message, problem) = line.Target == SummaryTarget.Statement
                ? await Webignite.Desktop.Statementing.DraftAsync(services, line.Customer!, line.CompanyId)
                : await Webignite.Desktop.Chasing.DraftAsync(services, services.Documents.Get(line.Chase!.Stored.Id) ?? line.Chase.Stored);
            if (message is not null)
                services.ShowNote?.Invoke(problem ? "Couldn't draft it" : line.Target == SummaryTarget.Statement ? "Nothing owed" : "Nothing to chase", message, null);
        }
        finally
        {
            Busy = false;
        }
    }
}

/// <summary>Something Claude or ChatGPT prepared, on Overview: what, why, who, and Confirm or Decline.</summary>
public sealed partial class ProposalWaitingRow(Webignite.Core.Assistants.AssistantProposal proposal, OverviewViewModel owner)
{
    public string Title => proposal.Title;
    public string Detail => $"{proposal.From}" + (proposal.Why is { } why ? ": " + why : "")
        + (proposal.Kind is Webignite.Core.Assistants.ProposalKind.Reply or Webignite.Core.Assistants.ProposalKind.Summary or Webignite.Core.Assistants.ProposalKind.Chase
            ? ". Confirm opens it in Mail to read and send." : ".")
        + (owner.GuestsTold(proposal) is { } told ? " " + told : "");

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private Task Confirm() => owner.Confirm(proposal);

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void Decline() => owner.Decline(proposal);
}
