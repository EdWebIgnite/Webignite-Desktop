using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Calendar;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// The diaries on Overview: the days ahead across every calendar looked after, each appointment with its time in
/// both zones and anything wrong with it, and a way to add, change or remove one without leaving the page. The
/// editor is only made when it is opened, as Overview is on screen from the start.
/// </summary>
public sealed partial class OverviewDiaryPart(AppServices services, Action changed) : ObservableObject
{
    /// <summary>How many days ahead the card shows; the diary checks look two weeks out.</summary>
    public const int DaysShown = 7;
    public const int DaysChecked = 14;

    public ObservableCollection<DiaryDayRow> Days { get; } = [];

    [ObservableProperty] public partial string Hours { get; private set; } = "";
    [ObservableProperty] public partial bool IsEmpty { get; private set; }
    [ObservableProperty] public partial bool HasCalendars { get; private set; }

    /// <summary>The add or change form, while it is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing))]
    public partial DiaryEditor? Editor { get; private set; }

    public bool IsEditing => Editor is not null;

    /// <summary>The problems over the two weeks ahead, for the headline card.</summary>
    public IReadOnlyList<DiaryFlag> Flags { get; private set; } = [];

    /// <summary>Changes that would fix a clash or make room to travel, each made only when clicked (the first few).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProposals))]
    public partial IReadOnlyList<ProposalRow> Proposals { get; private set; } = [];

    public bool HasProposals => Proposals.Count > 0;

    public const int ProposalsShown = 4;

    /// <summary>What happened with the last change made, or why it couldn't be.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProposalMessage))]
    public partial string ProposalMessage { get; private set; } = "";

    public bool HasProposalMessage => ProposalMessage.Length > 0;

    internal async Task Make(DiaryProposal proposal)
    {
        var problem = await services.GoogleDiaries.MakeAsync(proposal);
        ProposalMessage = problem ?? "";
        Refresh();
        changed();
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public void Refresh()
    {
        var settings = services.Settings.Diaries;
        var today = Today;
        var events = services.Store.ListEvents(today, today.AddDays(DaysChecked));
        var zones = AttendeeZones.Of(services);
        Flags = Diaries.Check(events, settings, today, today.AddDays(DaysChecked), zones);
        Proposals = [.. DiaryProposals.For(Flags, events, settings).Take(ProposalsShown).Select(p => new ProposalRow(p, this))];
        Hours = Diaries.WorkingHours(today, settings);
        HasCalendars = settings.Calendars.Count > 0;
        Days.Clear();
        for (var d = 0; d < DaysShown; d++)
        {
            var day = today.AddDays(d);
            var onDay = events.Where(e => e.Date == day).OrderBy(e => e.Start is null ? 0 : 1).ThenBy(e => e.Start).ToList();
            if (onDay.Count == 0)
                continue;
            var rows = onDay.Select(e => new DiaryRow(e, settings, zones, Flags.Where(f => f.Events.Any(x => x.Id == e.Id)).Select(f => f.Text).ToList(), Edit)).ToList();
            Days.Add(new DiaryDayRow(Wording.Capital(Wording.Day(day, today)), day.ToString("ddd d MMM", CultureInfo.CurrentCulture), rows));
        }
        IsEmpty = Days.Count == 0;
    }

    /// <summary>A new appointment, in the first diary, today at the start of the working day.</summary>
    [RelayCommand]
    private void Add() => Open(null);

    private void Edit(CalendarEvent e) => Open(e);

    // One half typed stays, and says why the other doesn't open.
    private void Open(CalendarEvent? e)
    {
        if (Editor is { HasTyping: true } typing)
            typing.SayOpen();
        else
            Editor = new DiaryEditor(services, e, Saved, Closed);
    }

    private void Saved()
    {
        Editor = null;
        Refresh();
        changed();
    }

    private void Closed() => Editor = null;
}

/// <summary>A change that would fix a diary problem, with its button.</summary>
public sealed partial class ProposalRow(DiaryProposal proposal, OverviewDiaryPart owner) : ObservableObject
{
    public string Text => proposal.Text;
    public string Day => string.Join(". ", new[] { Wording.Capital(Wording.Day(proposal.Before.Date, DateOnly.FromDateTime(DateTime.Today))), DiaryProposals.GuestsTold(proposal.Before) }.OfType<string>());
    public string Where => proposal.Before.GoogleId is null ? "On this PC" : "In Google Calendar";

    [ObservableProperty] public partial bool Making { get; private set; }

    [RelayCommand]
    private async Task Make()
    {
        Making = true;
        try
        {
            await owner.Make(proposal);
        }
        finally
        {
            Making = false;
        }
    }
}

/// <summary>One day on the card: its name ("Today", "Tomorrow", "Friday"), its date, and what is in it.</summary>
public sealed record DiaryDayRow(string Name, string Date, IReadOnlyList<DiaryRow> Rows);

/// <summary>One appointment on the card: which diary, when in both zones, what and where, and what is wrong with it.</summary>
public sealed partial class DiaryRow(CalendarEvent e, DiarySettings settings, IReadOnlyDictionary<string, string> zones, IReadOnlyList<string> problems, Action<CalendarEvent> edit)
{
    private readonly DiaryCalendar? calendar = settings.Calendars.FirstOrDefault(c => c.Key == e.Calendar);

    public string Title => e.Title;
    /// <summary>In both of the diaries' and the assistant's zones, then the time for anyone on it abroad: "15:00 UK · 17:00 SAST · 10:00 New York".</summary>
    public string Time => e.Start is { } start
        ? Diaries.Both(e.Date, start, settings) + (TimeZones.Others(e, settings.TheirZone, zones, settings.MyZone) is { Length: > 0 } others ? " · " + others : "")
        : "All day";
    public string Diary => calendar?.Name ?? "";
    public bool HasDiary => calendar is not null;
    public string Colour => calendar?.Colour ?? "grey";
    public string Where => e.Location ?? "";
    public bool HasWhere => !string.IsNullOrWhiteSpace(e.Location);
    public string Problems => string.Join(" · ", problems);
    public bool HasProblems => problems.Count > 0;

    [RelayCommand]
    private void Edit() => edit(e);
}

/// <summary>
/// Adding or changing an appointment from Overview: which diary, what, when, how long, where, the link to join and
/// who is invited. Saving changes the appointment as it is stored now; removing it can be undone.
/// </summary>
public sealed partial class DiaryEditor : ObservableObject
{
    private readonly AppServices services;
    private readonly CalendarEvent? editing;
    private readonly Action saved;
    private readonly Action closed;

    public DiaryEditor(AppServices services, CalendarEvent? editing, Action saved, Action closed)
    {
        this.services = services;
        this.editing = editing;
        this.saved = saved;
        this.closed = closed;
        var settings = services.Settings.Diaries;
        Calendars = settings.Calendars;
        Calendar = Calendars.FirstOrDefault(c => c.Key == editing?.Calendar) ?? Calendars.FirstOrDefault();
        Title = editing?.Title ?? "";
        Day = (editing?.Date ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue);
        Start = (editing is null ? settings.WorkStart : editing.Start)?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
        Minutes = editing?.Start is { } s && editing.End is { } end ? ((int)(end - s).TotalMinutes).ToString(CultureInfo.InvariantCulture) : "60";
        Where = editing?.Location ?? "";
        Link = editing?.JoinLink ?? "";
        Who = string.Join(", ", editing?.Attendees ?? []);
        Agenda = editing?.Notes ?? "";
        opened = Typed;
    }

    // As it was opened, to know whether anything was typed.
    private readonly (DiaryCalendar?, string, DateTime?, string, string, string, string, string, string) opened;
    private (DiaryCalendar?, string, DateTime?, string, string, string, string, string, string) Typed => (Calendar, Title, Day, Start, Minutes, Where, Link, Who, Agenda);

    internal bool HasTyping => Typed != opened;

    internal void SayOpen() => Message = "Save or cancel this one first.";

    public bool IsNew => editing is null;
    public string Heading => IsNew ? "New appointment" : "Change appointment";
    public string StartHint => $"Start, in {Diaries.Label(services.Settings.Diaries.TheirZone)} time. Empty for all day.";

    public IReadOnlyList<DiaryCalendar> Calendars { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GoogleHint))]
    public partial DiaryCalendar? Calendar { get; set; }

    /// <summary>What saving does beyond this PC, for a diary read from Google; empty for one kept here.</summary>
    public string GoogleHint => services.IsDemo || Calendar?.GoogleId is not { Length: > 0 } ? ""
        : services.GoogleDiaries.IsOn ? "Goes in Google Calendar, which mails everyone invited."
        : "Google isn't connected, so this stays on this PC and nobody is invited.";
    [ObservableProperty] public partial string Title { get; set; }
    [ObservableProperty] public partial DateTime? Day { get; set; }
    [ObservableProperty] public partial string Start { get; set; }
    [ObservableProperty] public partial string Minutes { get; set; }
    [ObservableProperty] public partial string Where { get; set; }
    [ObservableProperty] public partial string Link { get; set; }
    [ObservableProperty] public partial string Who { get; set; }
    [ObservableProperty] public partial string Agenda { get; set; }
    [ObservableProperty] public partial string Message { get; private set; } = "";

    [RelayCommand]
    private async Task Save()
    {
        if (string.IsNullOrWhiteSpace(Title))
        {
            Message = "Say what it is first.";
            return;
        }
        if (Day is not { } day)
        {
            Message = "Pick the day.";
            return;
        }
        TimeOnly? start = null;
        if (Start.Trim().Length > 0)
        {
            if (!TimeOnly.TryParseExact(Start.Trim(), ["HH:mm", "H:mm", "HH.mm", "H.mm", "HHmm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            {
                Message = "Write the start like 14:30, or leave it empty for all day.";
                return;
            }
            start = at;
        }
        var minutes = int.TryParse(Minutes, NumberStyles.None, CultureInfo.InvariantCulture, out var m) && m is > 0 and <= 24 * 60 ? m : 60;
        var link = Link.Trim().Length > 0 ? MeetingInvites.TypedLink(Link) ?? Link.Trim() : null;
        var stored = (editing is null ? null : services.Store.ListEvents(editing.Date, editing.Date).FirstOrDefault(e => e.Id == editing.Id)) ?? editing;
        // Changed only here, a meeting read from Google would be back as it was at the next read.
        if (stored?.GoogleId is not null)
        {
            Message = AgendaMoves.InGoogle(stored, "changed");
            return;
        }
        var baseEvent = stored ?? new CalendarEvent { Id = CalendarEvent.NewId(), Title = Title.Trim(), Date = DateOnly.FromDateTime(day) };
        var saving = baseEvent with
        {
            Title = Title.Trim(),
            Date = DateOnly.FromDateTime(day),
            Start = start,
            End = start is { } from ? DayHours.EndAfter(from, minutes) : null,
            Calendar = Calendar?.Key,
            Location = Where.Trim().Length > 0 ? Where.Trim() : null,
            JoinLink = link,
            Attendees = [.. Who.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            Notes = Agenda.Trim().Length > 0 ? Agenda.Trim() : null,
        };
        var undoText = stored is null ? $"Added {saving.Title}" : $"Changed {saving.Title}";
        // Into a diary kept in Google: added there, with everyone on it invited. What was only on this PC makes way for it.
        if (services.GoogleDiaries.IsOn && Calendar?.GoogleId is { Length: > 0 } && saving.Span is null)
        {
            var contacts = services.Store.ListContacts();
            var people = saving.Attendees.Select(a => (Name: a, Address: a.Contains('@', StringComparison.Ordinal) ? a : Webignite.Core.Clients.ContactRules.Named(contacts, a)?.Email)).ToList();
            var (made, problem) = await services.GoogleDiaries.AddAsync([saving], [.. people.Select(p => p.Address).OfType<string>().Where(a => a.Length > 0)], undoText, () =>
            {
                if (stored is not null)
                    services.Store.SaveEvent(stored);
            });
            if (made.Count == 0)
            {
                Message = problem ?? "Google didn't take it.";
                return;
            }
            if (stored is not null && made[0].Id != stored.Id)
                services.Store.DeleteEvent(stored.Id);
            var unknown = people.Where(p => p.Address is not { Length: > 0 }).Select(p => p.Name).ToList();
            if (unknown.Count > 0)
                services.ShowNote?.Invoke(saving.Title, $"No invitation went to {FindTime.Names(unknown)}: there is no email address for them in Contacts.", null);
            services.TodayChanged();
            saved();
            return;
        }
        // Undo: a new appointment goes again; a changed one goes back to how it was.
        var back = AgendaMoves.Replace(services, stored ?? saving, EventDays.Changed(saving));
        services.TodayChanged();
        services.OfferUndo(undoText, () =>
        {
            back();
            if (stored is null)
                services.Store.DeleteEvent(saving.Id);
            services.TodayChanged();
        });
        saved();
    }

    [RelayCommand]
    private void Remove()
    {
        if (editing is not { } gone)
            return;
        if (gone.GoogleId is not null)
        {
            Message = AgendaMoves.InGoogle(gone, "deleted");
            return;
        }
        AgendaMoves.Delete(services, gone.Id, $"Removed {gone.Title}", services.TodayChanged);
        saved();
    }

    [RelayCommand]
    private void Cancel() => closed();
}
