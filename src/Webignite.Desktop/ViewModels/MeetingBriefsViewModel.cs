using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Meeting briefs, in the Planner: the next working day's meetings (or today's), and for the one picked a prep pack
/// (<see cref="MeetingBriefs"/>): who is coming, their client, the last mails, open tasks and invoices, files changed
/// lately, the agenda and the link to join. Draft a brief opens it as a mail to the person it is for, and Save as PDF
/// writes it out (<c>Webignite.Tools</c>, read only when clicked). Reading a brief changes nothing.
/// </summary>
public sealed partial class MeetingBriefsViewModel : ViewModelBase, IRefreshable
{
    private readonly AppServices services;
    private MeetingPack? pack;

    public MeetingBriefsViewModel(AppServices services)
    {
        this.services = services;
        Day = MeetingBriefs.NextWorkingDay(PlannerPicks.Today);
        Refresh();
    }

    /// <summary>The day whose meetings are listed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToday), nameof(IsNext), nameof(DayTitle))]
    public partial DateOnly Day { get; private set; }

    public bool IsToday => Day == PlannerPicks.Today;
    public bool IsNext => Day == MeetingBriefs.NextWorkingDay(PlannerPicks.Today);
    public string NextLabel => MeetingBriefs.NextWorkingDay(PlannerPicks.Today) == PlannerPicks.Today.AddDays(1) ? "Tomorrow"
        : MeetingBriefs.NextWorkingDay(PlannerPicks.Today).ToString("dddd", CultureInfo.CurrentCulture);
    public string DayTitle => Day.ToString("dddd d MMMM", CultureInfo.CurrentCulture);

    public ObservableCollection<BriefMeetingRow> Meetings { get; } = [];
    public ObservableCollection<BriefSectionRow> Sections { get; } = [];
    public ObservableCollection<BriefPersonRow> People { get; } = [];
    public bool NoMeetings => Meetings.Count == 0;

    /// <summary>The people worked for, to send the brief to.</summary>
    public IReadOnlyList<string> SendTo { get; private set; } = [];
    [ObservableProperty] public partial string? SendToName { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBrief))]
    public partial string Title { get; private set; } = "";
    [ObservableProperty] public partial string When { get; private set; } = "";
    [ObservableProperty] public partial string? ClientName { get; private set; }
    [ObservableProperty] public partial bool CanJoin { get; private set; }
    [ObservableProperty] public partial string Message { get; set; } = "";

    public bool HasBrief => Title.Length > 0;

    /// <summary>The meeting whose brief shows, by id.</summary>
    public string? Showing { get; private set; }

    public void Refresh()
    {
        SendTo = [.. PlannerPicks.People(services).Select(p => p.Name)];
        OnPropertyChanged(nameof(SendTo));
        List(Showing);
    }

    [RelayCommand]
    private void ShowToday()
    {
        Day = PlannerPicks.Today;
        List(null);
    }

    [RelayCommand]
    private void ShowNext()
    {
        Day = MeetingBriefs.NextWorkingDay(PlannerPicks.Today);
        List(null);
    }

    /// <summary>Opens on one meeting's brief, whatever its day (the diary's Prepare a brief, the morning card's Open).</summary>
    public void ShowMeeting(string eventId)
    {
        if (services.Store.GetEvent(eventId) is not { } meeting)
            return;
        Day = meeting.Date;
        List(eventId);
    }

    private void List(string? pick)
    {
        var events = services.Store.ListEvents(Day, Day);
        var worth = MeetingBriefs.Worth(events, services.Settings.Diaries, Day).ToList();
        // A meeting asked for by name shows even when it wouldn't be listed (nobody invited yet).
        if (pick is not null && worth.All(e => e.Id != pick) && events.FirstOrDefault(e => e.Id == pick) is { } asked)
            worth.Insert(0, asked);
        Meetings.Clear();
        foreach (var meeting in worth)
            Meetings.Add(new BriefMeetingRow(meeting, this));
        OnPropertyChanged(nameof(NoMeetings));
        Pick(worth.FirstOrDefault(e => e.Id == pick) ?? worth.FirstOrDefault());
    }

    internal void Pick(CalendarEvent? meeting)
    {
        Showing = meeting?.Id;
        foreach (var row in Meetings)
            row.IsOpen = row.Meeting.Id == Showing;
        Sections.Clear();
        People.Clear();
        pack = meeting is null ? null : PlannerPicks.Pack(services, meeting);
        if (pack is null)
        {
            Title = When = "";
            ClientName = null;
            CanJoin = false;
            return;
        }
        Title = pack.Meeting.Title;
        When = MeetingBriefs.When(pack.Meeting);
        ClientName = pack.Client?.Called;
        CanJoin = Uri.TryCreate(pack.JoinLink, UriKind.Absolute, out var link) && link.Scheme == Uri.UriSchemeHttps;
        foreach (var (heading, lines) in MeetingBriefs.Sections(pack, PlannerPicks.Today).Where(s => s.Heading is not ("Who's coming" or "Join")))
            Sections.Add(new BriefSectionRow(heading, lines));
        foreach (var person in pack.People)
            People.Add(new BriefPersonRow(person, this));
        // The brief goes to the person whose diary the meeting is in, else the first person worked for.
        var owner = services.Settings.Diaries.Calendars.FirstOrDefault(c => c.Key == pack.Meeting.Calendar)?.Name;
        SendToName = SendTo.FirstOrDefault(n => n == owner) ?? SendTo.FirstOrDefault();
    }

    /// <summary>The brief as a mail to the person picked, opened in Mail; nothing goes until Send.</summary>
    [RelayCommand]
    private void DraftBrief()
    {
        if (pack is null)
            return;
        if (services.Drafts.EverydayMailbox is not { } mailbox)
        {
            Message = MailDrafts.NoMailbox;
            return;
        }
        var person = PlannerPicks.People(services).FirstOrDefault(p => p.Name == SendToName);
        var (subject, body) = MeetingBriefs.Draft(pack, PlannerPicks.Today, person?.Name, services.Me().Name);
        var to = person is null ? null : PlannerPicks.ContactOf(services, person)?.Email;
        var opened = services.Drafts.Open(new MailDraft(mailbox, to, subject, body)
        {
            Note = "The brief, gathered from Contacts, mail, tasks, invoices and the client's folder. Read it through before you send it.",
            NoAddress = "Type who it goes to in To.",
        });
        Message = opened ? $"The brief is open in Mail. Nothing goes to {person?.Name ?? "anyone"} until you click Send." : MailDrafts.AnotherOpen;
    }

    [RelayCommand]
    private Task Join() =>
        Uri.TryCreate(pack?.JoinLink, UriKind.Absolute, out var link) ? AppServices.OpenInBrowser(link) : Task.CompletedTask;

    [RelayCommand]
    private void OpenClient()
    {
        if (pack?.Client is { } client)
            services.Go.Client(client);
    }

    [RelayCommand]
    private void OpenInDiary()
    {
        if (pack is not null)
            services.Go.Diary(pack.Meeting.Date);
    }

    internal void OpenPerson(PackPerson person)
    {
        if (person.ContactId is { } id)
            services.Go.Person(id);
    }

    /// <summary>The brief as a PDF (made by Webignite.Tools, only when asked).</summary>
    public byte[]? MakePdf() => pack is null ? null
        : Webignite.Tools.TravelPdfMaker.Make("Brief: " + pack.Meeting.Title, MeetingBriefs.When(pack.Meeting),
            [("Who's coming", pack.People.Count == 0 ? ["Nobody is invited yet."] : [.. pack.People.Select(p => p.Line)]),
                .. MeetingBriefs.Sections(pack, PlannerPicks.Today).Where(s => s.Heading != "Who's coming")]);

    public string PdfName => $"Brief, {string.Join("_", Title.Split(Path.GetInvalidFileNameChars()))}.pdf";
}

/// <summary>A meeting in the list on the left.</summary>
public sealed partial class BriefMeetingRow(CalendarEvent meeting, MeetingBriefsViewModel page) : ObservableObject
{
    public CalendarEvent Meeting => meeting;
    public string Time => meeting.Start?.ToString("t", CultureInfo.CurrentCulture) ?? "All day";
    public string Title => meeting.Title;
    public string Who => meeting.Customer ?? string.Join(", ", meeting.Attendees.Take(2));

    [ObservableProperty] public partial bool IsOpen { get; set; }

    [RelayCommand]
    private void Pick() => page.Pick(meeting);
}

public sealed record BriefSectionRow(string Heading, IReadOnlyList<string> Lines);

/// <summary>Someone coming: their line and notes, and Open when they are in Contacts.</summary>
public sealed partial class BriefPersonRow(PackPerson person, MeetingBriefsViewModel page)
{
    public string Line => person.Line;
    public string? Email => person.Email;
    public bool HasEmail => person.Email is { Length: > 0 };
    public bool InContacts => person.ContactId is not null;

    [RelayCommand]
    private void Open() => page.OpenPerson(person);
}
