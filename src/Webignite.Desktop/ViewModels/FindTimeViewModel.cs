using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Find a time, in the Planner: pick the people worked for (and anyone else, from Contacts), a length and the days;
/// the app finds 3 to 5 times free in all their diaries (<see cref="FindTime"/>), inside the working day and clear of
/// travel. Draft the mail opens "Would any of these suit?" in Mail, and the offer is kept so the answer can be read;
/// nothing is booked until Book this, which puts the meeting in the diary (Google too) with Undo.
/// </summary>
public sealed partial class FindTimeViewModel : ViewModelBase, IRefreshable
{
    private readonly AppServices services;
    private MailSummary? replyTo;

    public FindTimeViewModel(AppServices services)
    {
        this.services = services;
        var today = PlannerPicks.Today;
        From = today.AddDays(1).ToDateTime(TimeOnly.MinValue);
        To = today.AddDays(14).ToDateTime(TimeOnly.MinValue);
        foreach (var person in PlannerPicks.People(services))
            People.Add(new FindPersonRow(person.Id, person.Name, person.Colour) { IsPicked = true });
        Refresh();
    }

    public ObservableCollection<FindPersonRow> People { get; } = [];
    public ObservableCollection<FindOptionRow> Options { get; } = [];
    public ObservableCollection<FindOfferRow> Offers { get; } = [];

    public static IReadOnlyList<Choice<int>> Lengths { get; } =
        [new("15 minutes", 15), new("30 minutes", 30), new("45 minutes", 45), new("1 hour", 60), new("1½ hours", 90), new("2 hours", 120)];

    [ObservableProperty] public partial Choice<int> Length { get; set; } = Lengths[1];
    [ObservableProperty] public partial string Title { get; set; } = "";

    /// <summary>Others to invite, by name from Contacts or address, separated by commas.</summary>
    [ObservableProperty] public partial string Others { get; set; } = "";
    [ObservableProperty] public partial DateTime? From { get; set; }
    [ObservableProperty] public partial DateTime? To { get; set; }
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial string ReplyLine { get; private set; } = "";

    /// <summary>The days left out and why: "Not looked at: Fri 25 Dec (Christmas Day)".</summary>
    [ObservableProperty] public partial string SkippedLine { get; private set; } = "";

    public bool HasOptions => Options.Count > 0;
    public bool HasOffers => Offers.Count > 0;

    /// <summary>The times are found in the diaries' zone; the mail gives them in this PC's while the reader's zone isn't kept.</summary>
    public string ZoneLine
    {
        get
        {
            var diaries = Diaries.Label(services.Settings.Diaries.TheirZone);
            var pc = PcZoneLabel;
            return diaries == pc ? $"Times are in {diaries} time, in every diary picked."
                : $"Times below are in {diaries} time (the diaries'). The mail gives them in this PC's time ({pc}), as contacts' time zones aren't kept yet, and says so.";
        }
    }

    private static string PcZoneLabel => Diaries.Label(TimeZoneInfo.Local.HasIanaId ? TimeZoneInfo.Local.Id
        : TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var iana) ? iana : TimeZoneInfo.Local.StandardName);

    public void Refresh() => ListOffers();

    /// <summary>Opens with people, a title and the request it answers filled in (Overview's meeting requests, a contact's menu).</summary>
    public void Start(FindTimeStart start)
    {
        if (start.PeopleIds.Count > 0)
            foreach (var person in People)
                person.IsPicked = start.PeopleIds.Contains(person.Id);
        var contacts = services.Store.ListContacts();
        Others = string.Join(", ", start.Others.Select(p => p.Name is { Length: > 0 } name && ContactRules.Named(contacts, name) is not null ? name
            : p.Address.Length == 0 ? p.Name ?? "" : p.ToString()));
        Title = start.Title ?? "";
        if (start.Minutes is { } minutes)
            Length = Lengths.FirstOrDefault(l => l.Value == minutes) ?? Length;
        replyTo = start.ReplyTo;
        ReplyLine = replyTo is null ? "" : $"Answering {replyTo.From?.Display ?? "their"} mail: {replyTo.Subject}";
        Find().Forget("Finding a time", tell: true);
    }

    /// <summary>The diaries of the people picked.</summary>
    private List<string> PickedDiaries()
    {
        var people = PlannerPicks.People(services);
        return [.. People.Where(p => p.IsPicked).Select(p => people.FirstOrDefault(x => x.Id == p.Id)).OfType<Webignite.Core.Projects.Principal>()
            .Select(p => PlannerPicks.DiaryOf(services, p)).OfType<string>()];
    }

    /// <summary>The others typed, as people with an address where Contacts or the text gives one.</summary>
    private List<MailPerson> OtherPeople()
    {
        var contacts = services.Store.ListContacts();
        var people = new List<MailPerson>();
        foreach (var typed in Others.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var known = ContactRules.Named(contacts, typed);
            if (known is not null)
                people.Add(new MailPerson(known.Name, known.Email ?? ""));
            else if (typed.Contains('@', StringComparison.Ordinal) && Recipients.Parse(typed).People is [var parsed, ..])
                people.Add(ContactRules.WithEmail(contacts, parsed.Address) is { } byMail ? new MailPerson(byMail.Name, parsed.Address) : parsed);
            else
                people.Add(new MailPerson(typed, ""));
        }
        return people;
    }

    /// <summary>The diaries are being read from Google for the days asked, before looking.</summary>
    [ObservableProperty] public partial bool IsLooking { get; private set; }

    [RelayCommand]
    private async Task Find()
    {
        var diaries = PickedDiaries();
        if (diaries.Count == 0)
        {
            Message = "Pick at least one person whose diary to look in.";
            return;
        }
        var from = From is { } f ? DateOnly.FromDateTime(f) : PlannerPicks.Today;
        var to = To is { } t ? DateOnly.FromDateTime(t) : from.AddDays(14);
        if (to < from)
            (from, to) = (to, from);
        var settings = services.Settings.Diaries;
        // Days further on than the diaries are read by themselves are read first: unread, they would all look free.
        var notRead = "";
        if (services.GoogleDiaries.IsOn && to > services.GoogleDiaries.ReadTo)
        {
            IsLooking = true;
            Message = "Reading the diaries from Google first.";
            var problem = await services.GoogleDiaries.ReadAsync(CancellationToken.None, to);
            IsLooking = false;
            if (problem is not null)
            {
                to = services.GoogleDiaries.ReadTo;
                notRead = $"{problem} Only looked up to {to.ToString("d MMMM", CultureInfo.CurrentCulture)}, as the diaries aren't read further than that. ";
                if (from > to)
                {
                    Options.Clear();
                    OnPropertyChanged(nameof(HasOptions));
                    SkippedLine = "";
                    Message = $"{problem} The diaries are only read up to {to.ToString("d MMMM", CultureInfo.CurrentCulture)}, so there is no telling what is free after that.";
                    return;
                }
            }
        }
        var events = services.Store.ListEvents(from, to);
        var ask = new FindTimeAsk
        {
            Diaries = diaries,
            Minutes = Length.Value,
            From = from,
            To = to,
            DayStarts = MeetingRequests.DayStarts,
            DayEnds = MeetingRequests.DayEnds,
            Now = PlannerPicks.TheirNow(services),
            TravelMinutes = settings.TravelMinutes,
            HolidaysOf = settings.TheirZone,
            Count = FindTime.Most,
        };
        var found = FindTime.Find(ask, events);
        Options.Clear();
        foreach (var option in found)
            Options.Add(new FindOptionRow(option, FindTime.Both(option, settings)) { IsPicked = Options.Count < 4 });
        OnPropertyChanged(nameof(HasOptions));
        var skipped = FindTime.Skipped(ask, events);
        const int most = 4;
        SkippedLine = skipped.Count == 0 ? "" : "Not looked at: " + string.Join(", ", skipped.Take(most)
            .Select(s => $"{s.Day.ToString("ddd d MMM", CultureInfo.CurrentCulture)} ({s.Why})")) + (skipped.Count > most ? $" and {skipped.Count - most} more" : "") + ".";
        Message = notRead + (found.Count == 0 ? "No time is free in all those diaries then. Try more days or a shorter meeting." : "");
    }

    /// <summary>"Would any of these suit?" with the times ticked, opened in Mail; the offer is kept to book the answer.</summary>
    [RelayCommand]
    private void DraftMail()
    {
        var picked = Options.Where(o => o.IsPicked).Select(o => o.Option).ToList();
        if (picked.Count == 0)
        {
            Message = "Tick the times to offer first.";
            return;
        }
        var account = (replyTo is null ? null : services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == replyTo.AccountId)) ?? services.Drafts.EverydayMailbox;
        if (account is null)
        {
            Message = MailDrafts.NoMailbox;
            return;
        }
        var others = OtherPeople();
        var first = replyTo?.From is { } sender ? new MailPerson(sender.Name, sender.Address) : others.FirstOrDefault(o => o.Address.Length > 0) ?? others.FirstOrDefault();
        var names = People.Where(p => p.IsPicked).Select(p => p.Name).ToList();
        var settings = services.Settings.Diaries;
        var theirZone = Zone(settings.TheirZone);
        var inPcTime = FindTime.InZone(picked, theirZone, TimeZoneInfo.Local);
        var pc = PcZoneLabel;
        var (subject, body) = FindTime.Mail(inPcTime, Title.Trim(), first?.Name is { Length: > 0 } n ? PlannerPicks.FirstName(n) : null, FindTime.Names(names),
            services.Me().Name, pc + " time", $"All times are in {pc} time.", replyTo?.Subject);
        var to = string.Join(", ", (replyTo?.From is { } from ? [from.Address] : others.Select(o => o.Address)).Where(a => a.Length > 0));
        var opened = services.Drafts.Open(new MailDraft(account, to.Length == 0 ? null : to, subject, body)
        {
            InReplyTo = replyTo?.MessageId,
            Note = "The times offered are free in every diary picked today. Nothing is booked: when they answer, Book this on Find a time puts it in.",
        });
        if (!opened)
        {
            Message = MailDrafts.AnotherOpen;
            return;
        }
        var attendees = names.Where(n => n != services.Me().Name).Select(n => PlannerPicks.ContactOf(services.Store.ListContacts(), n) is { } c ? c.Name : n)
            .Concat(others.Select(o => o.Address.Length > 0 ? o.Address : o.Name ?? "")).Where(a => a.Length > 0);
        if (replyTo?.From is { } asked)
            attendees = attendees.Append(asked.Address);
        var offer = new FindTimeOffer
        {
            Id = FindTimeOffer.NewId(),
            Title = Title.Trim().Length > 0 ? Title.Trim() : subject,
            Subject = subject,
            ToName = first?.Name,
            ToAddress = replyTo?.From?.Address ?? others.FirstOrDefault(o => o.Address.Length > 0)?.Address,
            Diaries = PickedDiaries(),
            Attendees = [.. attendees.Distinct(StringComparer.OrdinalIgnoreCase)],
            Options = picked,
            Made = DateTimeOffset.Now,
        };
        services.Settings.FindTimeOffers = [offer, .. services.Settings.FindTimeOffers];
        ListOffers();
        Message = "The mail is open in Mail. Nothing goes until you click Send, and nothing is booked until you click Book this.";
    }

    private void ListOffers()
    {
        var inbox = Summaries.Inbox(services, 300);
        var theirZone = Zone(services.Settings.Diaries.TheirZone);
        Offers.Clear();
        foreach (var offer in services.Settings.FindTimeOffers.Where(o => o.Booked is null || o.Made > DateTimeOffset.Now.AddDays(-7)).Take(6))
            Offers.Add(new FindOfferRow(offer, FindTime.Answer(offer, inbox, FindTime.InZone(offer.Options, theirZone, TimeZoneInfo.Local)), services.Settings.Diaries, this));
        OnPropertyChanged(nameof(HasOffers));
    }

    /// <summary>Book this: the meeting goes in the first diary picked (and Google, inviting everyone), with Undo.</summary>
    internal async Task Book(FindTimeOffer offer, TimeOption option)
    {
        var diary = offer.Diaries.FirstOrDefault();
        if (diary is null)
            return;
        // Taken since it was offered: said first, and booked only when asked again.
        if (await TakenBy(offer, option) is { } taken && askedOver != (offer.Id, option))
        {
            askedOver = (offer.Id, option);
            Message = $"{FindTime.Show(option)} isn't free any more: {taken}. Click Book this again to book it all the same, or find another time.";
            return;
        }
        askedOver = null;
        var booking = FindTime.Booking(option, offer.Title, diary, offer.Attendees, null, null);
        var invite = offer.Attendees.Select(a => a.Contains('@', StringComparison.Ordinal) ? a : ContactRules.Named(services.Store.ListContacts(), a)?.Email)
            .OfType<string>().ToList();
        var (made, problem) = await services.GoogleDiaries.AddAsync([booking], invite, $"Booked {booking.Title} for {FindTime.Show(option)}",
            () => Mark(offer.Id, null, null));
        if (made.Count > 0)
            Mark(offer.Id, option, made[0].Id);
        // Only Google sends invitations, and the mail offering the times said one would come.
        var told = made.Count > 0 && made[0].GoogleId is null && invite.Count > 0
            ? $" No invitation went out, as this diary isn't in Google Calendar: let {FindTime.Names(invite)} know yourself." : "";
        Message = problem ?? $"{booking.Title} is in the diary for {FindTime.Show(option)}.{told}";
    }

    // The time that was found taken and said so, so a second click books it.
    private (string Offer, TimeOption Option)? askedOver;

    // What is in one of the diaries at a time offered, read afresh from Google where they are kept there; null when it is still free.
    private async Task<string?> TakenBy(FindTimeOffer offer, TimeOption option)
    {
        if (services.GoogleDiaries.IsOn)
            await services.GoogleDiaries.ReadAsync(CancellationToken.None, option.Day);
        return FindTime.Taken(option, offer.Diaries, services.Store.ListEvents(option.Day, option.Day)) is { } there
            ? there.Private ? "something private is there" : $"{there.Title} is there" : null;
    }

    private void Mark(string offerId, TimeOption? booked, string? eventId)
    {
        services.Settings.FindTimeOffers = [.. services.Settings.FindTimeOffers.Select(o => o.Id == offerId ? o with { Booked = booked, BookedEventId = eventId } : o)];
        ListOffers();
    }

    internal void Forget(FindTimeOffer offer)
    {
        var kept = services.Settings.FindTimeOffers;
        services.Settings.FindTimeOffers = [.. kept.Where(o => o.Id != offer.Id)];
        ListOffers();
        services.OfferUndo($"Forgot the times offered for {offer.Title}", () =>
        {
            services.Settings.FindTimeOffers = kept;
            ListOffers();
        });
    }

    internal void OpenMail(MailSummary mail) => services.Go.Mail(mail);

    private static TimeZoneInfo Zone(string id) => TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Local;
}

public sealed partial class FindPersonRow(string id, string name, string colour) : ObservableObject
{
    public string Id => id;
    public string Name => name;
    public string Colour => colour;

    [ObservableProperty] public partial bool IsPicked { get; set; }
}

/// <summary>A time found: in the diaries' time and the assistant's, ticked to offer it.</summary>
public sealed partial class FindOptionRow(TimeOption option, string both) : ObservableObject
{
    public TimeOption Option => option;
    public string Day => option.Day.ToString("dddd d MMMM", CultureInfo.CurrentCulture);
    public string Times => both;

    [ObservableProperty] public partial bool IsPicked { get; set; }
}

/// <summary>Times offered by mail: who to, the answer if one came, and Book this on each time.</summary>
public sealed partial class FindOfferRow(FindTimeOffer offer, FindTime.MailSummaryMatch? answer, DiarySettings diaries, FindTimeViewModel page)
{
    public string Title => offer.Title;
    public string To => offer.ToName ?? offer.ToAddress ?? "Not sent to anyone yet";
    public bool IsBooked => offer.Booked is not null;
    public string Answer => offer.Booked is { } booked ? $"Booked for {FindTime.Show(booked)}."
        : answer is null ? "No answer yet."
        : answer.Picked is { } i ? $"{answer.Mail.From?.Display ?? "They"} picked {FindTime.Show(offer.Options[i])}."
        : $"{answer.Mail.From?.Display ?? "They"} answered; read it to see which time.";
    public bool HasAnswer => answer is not null;
    public IReadOnlyList<FindOfferTimeRow> Times { get; } =
        [.. offer.Options.Select((o, i) => new FindOfferTimeRow(o, FindTime.Both(o, diaries), answer?.Picked == i, offer.Booked is null, () => page.Book(offer, o)))];

    [RelayCommand]
    private void OpenAnswer()
    {
        if (answer is not null)
            page.OpenMail(answer.Mail);
    }

    [RelayCommand]
    private void Forget() => page.Forget(offer);
}

public sealed partial class FindOfferTimeRow(TimeOption option, string both, bool picked, bool canBook, Func<Task> book)
{
    public string Text => option.Day.ToString("ddd d MMM", CultureInfo.CurrentCulture) + ", " + both;
    public bool Picked => picked;
    public bool CanBook => canBook;

    [RelayCommand]
    private Task Book() => book();
}
