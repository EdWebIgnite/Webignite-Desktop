using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Family;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Family, in the Planner: the reminders due (a birthday with no gift yet, a holiday coming, an appointment
/// tomorrow), then the next eight weeks of school terms and holidays, clubs, appointments and birthdays, each one put
/// in the family diary on a click. Kept in setting <c>family</c>, shared. Family mail has its own group in Mail.
/// </summary>
public sealed partial class FamilyViewModel : ViewModelBase, IRefreshable
{
    public const int WeeksShown = 8;
    private readonly AppServices services;

    public FamilyViewModel(AppServices services)
    {
        this.services = services;
        Refresh();
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public ObservableCollection<FamilyReminderRow> Reminders { get; } = [];
    public ObservableCollection<FamilyOccasionRow> Coming { get; } = [];
    public bool HasReminders => Reminders.Count > 0;
    public bool IsEmpty => Coming.Count == 0;

    [ObservableProperty] public partial string Message { get; set; } = "";

    public static IReadOnlyList<Choice<FamilyKind>> Kinds { get; } =
    [
        new("Appointment", FamilyKind.Appointment), new("Birthday", FamilyKind.Birthday), new("Club (each week)", FamilyKind.Club),
        new("School term", FamilyKind.Term), new("Holiday", FamilyKind.Holiday), new("Other", FamilyKind.Other),
    ];

    [ObservableProperty] public partial Choice<FamilyKind> Kind { get; set; } = Kinds[0];
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Who { get; set; } = "";
    [ObservableProperty] public partial DateTime? Date { get; set; }
    [ObservableProperty] public partial DateTime? Until { get; set; }
    [ObservableProperty] public partial string Time { get; set; } = "";
    [ObservableProperty] public partial string Where { get; set; } = "";
    [ObservableProperty] public partial string Gift { get; set; } = "";

    public void Refresh()
    {
        var dates = services.Settings.Family;
        var today = Today;
        Reminders.Clear();
        foreach (var reminder in FamilyDates.Due(dates, today))
            Reminders.Add(new FamilyReminderRow(reminder, this));
        var inDiary = services.Store.ListEvents(today, today.AddDays(WeeksShown * 7)).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        Coming.Clear();
        foreach (var occasion in FamilyDates.Between(dates, today, today.AddDays(WeeksShown * 7)))
            Coming.Add(new FamilyOccasionRow(occasion, inDiary.Contains(FamilyDates.ToEvent(occasion, "").Id), this));
        OnPropertyChanged(nameof(HasReminders));
        OnPropertyChanged(nameof(IsEmpty));
        ShowKits();
    }

    [RelayCommand]
    private void Add()
    {
        if (Title.Trim().Length == 0 || Date is not { } date)
        {
            Message = "Say what it is and the day.";
            return;
        }
        var added = new FamilyDate
        {
            Id = FamilyDate.NewId(), Kind = Kind.Value, Title = Title.Trim(), Date = DateOnly.FromDateTime(date),
            Who = Blank(Who), Until = Until is { } until ? DateOnly.FromDateTime(until) : null,
            Time = TimeOnly.TryParseExact(Time.Trim(), ["H:mm", "HH:mm", "%H"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null,
            Where = Blank(Where), Gift = Blank(Gift),
        };
        services.Settings.Family = [.. services.Settings.Family, added];
        Title = Who = Time = Where = Gift = Message = "";
        Date = Until = null;
        Refresh();
    }

    private static string? Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    internal void Remove(FamilyDate date)
    {
        var before = services.Settings.Family;
        services.Settings.Family = [.. before.Where(d => d.Id != date.Id)];
        Refresh();
        services.OfferUndo($"Took {date.Title} off", () =>
        {
            services.Settings.Family = before;
            Refresh();
        });
    }

    internal void GiftBought(FamilyDate date)
    {
        services.Settings.Family = [.. services.Settings.Family.Select(d => d.Id == date.Id ? d with { GiftBought = true } : d)];
        Refresh();
        services.OfferUndo($"Gift bought for {date.Title}", () =>
        {
            services.Settings.Family = [.. services.Settings.Family.Select(d => d.Id == date.Id ? d with { GiftBought = false } : d)];
            Refresh();
        });
    }

    /// <summary>Puts one occasion in the family diary (the diary marked Family), with Undo.</summary>
    internal void PutInDiary(FamilyOccasion occasion)
    {
        if (services.Settings.Diaries.Calendars.FirstOrDefault(c => c.Family) is not { } diary)
        {
            Message = "Mark one diary as the family's first (Settings, People and companies, or Diaries and hours).";
            return;
        }
        var made = services.Store.SaveEvent(FamilyDates.ToEvent(occasion, diary.Key));
        Refresh();
        services.OfferUndo($"Put {made.Title} in the family diary", () =>
        {
            services.Store.DeleteEvent(made.Id);
            Refresh();
        });
    }

    /// <summary>A to-do for the family to get a birthday's gift, due two weeks before it (<see cref="FamilyDates.GiftTask"/>), with Undo.</summary>
    internal void MakeGiftTask(FamilyOccasion birthday)
    {
        var task = FamilyDates.GiftTask(birthday, Today, services.Team().People.FirstOrDefault(p => p.Family)?.Id, DateTimeOffset.UtcNow);
        if (services.Store.ListTasks().FirstOrDefault(t => t.AutoKey == task.AutoKey && !t.Done) is { } there)
        {
            Message = $"\"{there.Title}\" is on the list already.";
            return;
        }
        var made = services.Store.SaveTask(task);
        services.AreasChanged?.Invoke(["todos"]);
        services.OfferUndo($"{made.Title}, due {Webignite.Core.Wording.Day(made.Due ?? Today, Today)}", () =>
        {
            services.Store.DeleteTask(made.Id);
            services.AreasChanged?.Invoke(["todos"]);
        });
    }

    // Term dates from a school's calendar

    [ObservableProperty] public partial string ImportLink { get; set; } = "";
    [ObservableProperty] public partial string ImportWho { get; set; } = "";
    [ObservableProperty] public partial bool Importing { get; private set; }

    /// <summary>Reads a school's calendar from its link (webcal:// too) and puts its term dates in, with Undo.</summary>
    [RelayCommand]
    private async Task ImportFromLink()
    {
        if (Webignite.Core.Family.SchoolCalendar.Link(ImportLink) is not { } url)
        {
            Message = "Paste the school calendar's link, starting https:// or webcal://.";
            return;
        }
        Importing = true;
        try
        {
            var text = await services.WebHttp.GetStringAsync(url);
            Import(text);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            Message = "Couldn't read that link: " + e.Message;
        }
        finally
        {
            Importing = false;
        }
    }

    /// <summary>Reads a school's calendar file (.ics) and puts its term dates in, with Undo.</summary>
    public void ImportFile(string path) => Import(File.ReadAllText(path));

    /// <summary>
    /// Puts a school calendar's holidays, INSET days and term dates in the family dates: one imported before is
    /// updated, none added twice. Undo puts the dates back as they were.
    /// </summary>
    public void Import(string calendar)
    {
        var events = SchoolCalendar.Read(calendar, TimeZoneInfo.Local);
        if (events.Count == 0)
        {
            Message = "That calendar has no events in it.";
            return;
        }
        var before = services.Settings.Family;
        var result = SchoolCalendar.Merge(before, events, ImportWho, Today);
        Message = result.Summary;
        if (result.Added + result.Updated == 0)
            return;
        services.Settings.Family = result.Dates;
        Refresh();
        services.OfferUndo(result.Summary, () =>
        {
            services.Settings.Family = before;
            Refresh();
        });
    }

    // Kit and packing lists

    public ObservableCollection<KitListRow> Kits { get; } = [];
    public bool HasKits => Kits.Count > 0;

    public static IReadOnlyList<Choice<KitFor>> KitFors { get; } = [new("For a club", KitFor.Club), new("On a weekday", KitFor.Weekday), new("For a trip", KitFor.Trip)];
    public static IReadOnlyList<Choice<DayOfWeek>> Weekdays { get; } =
        [.. Webignite.Core.Alerts.MorningSweepSchedule.Week.Select(d => new Choice<DayOfWeek>(CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(d), d))];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KitIsClub), nameof(KitIsWeekday), nameof(KitIsTrip))]
    public partial Choice<KitFor> KitWhen { get; set; } = KitFors[0];

    public bool KitIsClub => KitWhen.Value == Webignite.Core.Family.KitFor.Club;
    public bool KitIsWeekday => KitWhen.Value == Webignite.Core.Family.KitFor.Weekday;
    public bool KitIsTrip => KitWhen.Value == Webignite.Core.Family.KitFor.Trip;

    [ObservableProperty] public partial string KitName { get; set; } = "";
    [ObservableProperty] public partial string KitWho { get; set; } = "";
    [ObservableProperty] public partial string KitItems { get; set; } = "";
    [ObservableProperty] public partial Choice<string>? KitClub { get; set; }
    [ObservableProperty] public partial Choice<DayOfWeek> KitDay { get; set; } = Weekdays[0];
    [ObservableProperty] public partial Choice<string>? KitTrip { get; set; }
    [ObservableProperty] public partial IReadOnlyList<Choice<string>> Clubs { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<Choice<string>> TripChoices { get; private set; } = [];

    private void ShowKits()
    {
        var family = services.Settings.Family;
        var trips = services.Settings.Trips;
        Kits.Clear();
        foreach (var list in services.Settings.KitLists)
            Kits.Add(new KitListRow(list, KitLists.When(list, family, trips), KitLists.TickedNow(list, family, Today), this));
        Clubs = [.. family.Where(d => d.Kind == FamilyKind.Club).Select(d => new Choice<string>((d.Who is { Length: > 0 } w ? w + ": " : "") + d.Title, d.Id))];
        TripChoices = [.. Webignite.Core.Travel.Trips.Upcoming(trips, Today).Select(t => new Choice<string>(t.Name, t.Id))];
        KitClub = Clubs.FirstOrDefault(c => c.Value == KitClub?.Value) ?? Clubs.FirstOrDefault();
        KitTrip = TripChoices.FirstOrDefault(c => c.Value == KitTrip?.Value) ?? TripChoices.FirstOrDefault();
        OnPropertyChanged(nameof(HasKits));
    }

    [RelayCommand]
    private void AddKit()
    {
        var items = KitLists.ReadItems(KitItems);
        if (KitName.Trim().Length == 0 || items.Count == 0)
        {
            Message = "Name the list and write what goes in it.";
            return;
        }
        if ((KitIsClub && KitClub is null) || (KitIsTrip && KitTrip is null))
        {
            Message = KitIsClub ? "Add the club first, then its kit list." : "Add the trip on Trips first, then its packing list.";
            return;
        }
        var club = KitIsClub ? services.Settings.Family.FirstOrDefault(d => d.Id == KitClub!.Value) : null;
        var list = new KitList
        {
            Id = KitList.NewId(), Name = KitName.Trim(), For = KitWhen.Value, Items = items,
            Who = Blank(KitWho) ?? club?.Who,
            ClubId = club?.Id, Day = KitIsWeekday ? KitDay.Value : null, TripId = KitIsTrip ? KitTrip!.Value : null,
        };
        services.Settings.KitLists = [.. services.Settings.KitLists, list];
        KitName = KitWho = KitItems = Message = "";
        ShowKits();
        services.OfferUndo($"Added the list {list.Name}", () =>
        {
            services.Settings.KitLists = [.. services.Settings.KitLists.Where(l => l.Id != list.Id)];
            ShowKits();
        });
    }

    internal void RemoveKit(KitList list)
    {
        var before = services.Settings.KitLists;
        services.Settings.KitLists = [.. before.Where(l => l.Id != list.Id)];
        ShowKits();
        services.OfferUndo($"Took the list {list.Name} off", () =>
        {
            services.Settings.KitLists = before;
            ShowKits();
        });
    }

    /// <summary>Ticks an item for this go; the ticks start again next week, or for the next trip.</summary>
    internal void Tick(KitList list, string item, bool on)
    {
        services.Settings.KitLists = [.. services.Settings.KitLists.Select(l => l.Id == list.Id ? KitLists.Tick(l, item, on, services.Settings.Family, Today) : l)];
        ShowKits();
        services.AreasChanged?.Invoke(["family"]);
    }

    /// <summary>The right-click menu on a family date: the family diary, the gift's to-do and Gift bought for a birthday, Remove.</summary>
    public IReadOnlyList<MenuLine> Menu(FamilyOccasion occasion, bool inDiary)
    {
        var lines = new List<MenuLine>();
        if (!inDiary && occasion.Date.Kind is not (FamilyKind.Term or FamilyKind.Holiday))
            lines.Add(new("Put in the family diary", () => PutInDiary(occasion)));
        if (occasion.Date.Kind == FamilyKind.Birthday && !occasion.Date.GiftBought)
        {
            lines.Add(new("Make a task for the gift", () => MakeGiftTask(occasion)) { Tip = $"A to-do for the family, due {FamilyDates.GiftDaysBefore} days before" });
            lines.Add(new("Gift bought", () => GiftBought(occasion.Date)));
        }
        lines.Add(MenuLine.Separator);
        lines.Add(new("Remove", () => Remove(occasion.Date)));
        return lines;
    }
}

public sealed partial class FamilyReminderRow(FamilyReminder reminder, FamilyViewModel owner)
{
    public string Title => reminder.Title;
    public string Text => reminder.Text;
    public bool Soon => reminder.Soon;
    public bool IsBirthday => reminder.Occasion.Date.Kind == FamilyKind.Birthday;

    /// <summary>Its right-click menu, made when asked for.</summary>
    public IReadOnlyList<MenuLine> Menu() => owner.Menu(reminder.Occasion, inDiary: true);

    [RelayCommand]
    private void Bought() => owner.GiftBought(reminder.Occasion.Date);
}

public sealed partial class FamilyOccasionRow(FamilyOccasion occasion, bool inDiary, FamilyViewModel owner)
{
    public string Day => occasion.On.ToString("ddd d MMM", CultureInfo.CurrentCulture) + (occasion.Ends is { } end && end > occasion.On ? " to " + end.ToString("ddd d MMM", CultureInfo.CurrentCulture) : "");
    public string Title => (occasion.Date.Who is { Length: > 0 } who && occasion.Date.Kind != FamilyKind.Birthday ? who + ": " : "") + occasion.Date.Title
        + (FamilyDates.Age(occasion) is { } age ? $" ({age})" : "");
    public string Detail => string.Join(" · ", new[]
    {
        occasion.Date.Time?.ToString("HH:mm", CultureInfo.InvariantCulture), occasion.Date.Where,
        occasion.Date.Kind == FamilyKind.Birthday ? (occasion.Date.GiftBought ? "Gift bought" : occasion.Date.Gift is { } g ? "Gift: " + g : "No gift yet") : null,
    }.Where(s => !string.IsNullOrEmpty(s)));
    public bool HasDetail => Detail.Length > 0;
    public bool InDiary => inDiary;
    public bool CanPutInDiary => !inDiary && occasion.Date.Kind is not (FamilyKind.Term or FamilyKind.Holiday);

    /// <summary>Its right-click menu, made when asked for.</summary>
    public IReadOnlyList<MenuLine> Menu() => owner.Menu(occasion, inDiary);

    [RelayCommand]
    private void PutInDiary() => owner.PutInDiary(occasion);

    [RelayCommand]
    private void Remove() => owner.Remove(occasion.Date);
}

/// <summary>A kit or packing list on Family: its name, when it is needed, and each item to tick for this go.</summary>
public sealed partial class KitListRow(KitList list, string when, IReadOnlyList<string> ticked, FamilyViewModel owner)
{
    public string Title => KitLists.Title(list);
    public string When => when;
    public IReadOnlyList<KitItemRow> Items { get; } = [.. list.Items.Select(i => new KitItemRow(list, i, ticked.Contains(i), owner))];

    [RelayCommand]
    private void Remove() => owner.RemoveKit(list);
}

/// <summary>One thing on a kit list, ticked once it is packed.</summary>
public sealed class KitItemRow(KitList list, string item, bool ticked, FamilyViewModel owner)
{
    public string Text => item;

    public bool IsTicked
    {
        get => ticked;
        set
        {
            if (value != ticked)
                owner.Tick(list, item, value);
        }
    }
}
