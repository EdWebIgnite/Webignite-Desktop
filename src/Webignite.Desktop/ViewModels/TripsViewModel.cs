using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Travel;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// The travel planner, in the Planner: trips down the side, and the one open with its days and legs (trains, flights,
/// hotels, taxis, a car and its charges, dinners, venues), what is still missing, a booking mail pasted in to make a
/// leg, files kept with a leg, and the travel document as a PDF. Trips are kept in setting <c>trips</c>, shared.
/// </summary>
public sealed partial class TripsViewModel : ViewModelBase, IRefreshable, ITabTitle
{
    private readonly AppServices services;

    public TripsViewModel(AppServices services)
    {
        this.services = services;
        Refresh();
    }

    public string? TabTitle => Open?.Name;

    public ObservableCollection<TripRow> Trips { get; } = [];
    public bool IsEmpty => Trips.Count == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpen), nameof(TabTitle))]
    public partial Trip? Open { get; private set; }

    public bool HasOpen => Open is not null;

    public ObservableCollection<TripDayRow> Days { get; } = [];
    public ObservableCollection<string> Gaps { get; } = [];
    public bool HasGaps => Gaps.Count > 0;

    [ObservableProperty] public partial string Message { get; set; } = "";

    // A new trip
    [ObservableProperty] public partial string NewName { get; set; } = "";
    [ObservableProperty] public partial DateTime? NewStarts { get; set; }
    [ObservableProperty] public partial DateTime? NewEnds { get; set; }
    [ObservableProperty] public partial Choice<string?>? NewFor { get; set; }
    public IReadOnlyList<Choice<string?>> ForChoices => [new("Nobody in particular", null), .. services.Team().People.Select(p => new Choice<string?>(p.Name, p.Id))];

    // A new leg
    public static IReadOnlyList<Choice<LegKind>> Kinds { get; } = [.. Enum.GetValues<LegKind>().Select(k => new Choice<LegKind>(Webignite.Core.Travel.Trips.Name(k), k))];
    [ObservableProperty] public partial Choice<LegKind> LegKindPicked { get; set; } = Kinds[0];
    [ObservableProperty] public partial string LegTitle { get; set; } = "";
    [ObservableProperty] public partial DateTime? LegDate { get; set; }
    [ObservableProperty] public partial string LegStarts { get; set; } = "";
    [ObservableProperty] public partial string LegEnds { get; set; } = "";
    [ObservableProperty] public partial DateTime? LegUntil { get; set; }
    [ObservableProperty] public partial string LegFrom { get; set; } = "";
    [ObservableProperty] public partial string LegTo { get; set; } = "";
    [ObservableProperty] public partial string LegProvider { get; set; } = "";
    [ObservableProperty] public partial string LegReference { get; set; } = "";
    [ObservableProperty] public partial bool LegElectric { get; set; }

    // A booking mail pasted in
    [ObservableProperty] public partial string BookingText { get; set; } = "";

    // Who is going: each traveller's profile summary, a passport warning, and Copy to booking.
    public ObservableCollection<TravellerRow> Travellers { get; } = [];
    public bool HasTravellers => Travellers.Count > 0;
    [ObservableProperty] public partial IReadOnlyList<Choice<string>> AddableTravellers { get; private set; } = [];
    [ObservableProperty] public partial Choice<string>? TravellerToAdd { get; set; }
    public bool CanAddTraveller => AddableTravellers.Count > 0;

    /// <summary>Copies text for a booking: set by the view, as the clipboard is the window's. A secret goes the password way (<see cref="SecretClipboard"/>).</summary>
    public Func<string, bool, Task>? Copy { get; set; }

    /// <summary>Travel profiles, made only while shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsProfiles), nameof(ShowsTrip))]
    public partial TravelProfilesPart? Profiles { get; private set; }

    public bool ShowsProfiles => Profiles is not null;
    public bool ShowsTrip => Profiles is null && HasOpen;

    partial void OnOpenChanged(Trip? value) => OnPropertyChanged(nameof(ShowsTrip));

    [RelayCommand]
    private void ToggleProfiles() => Profiles = Profiles is null ? new TravelProfilesPart(services, () => Show(Open is { } open ? services.Settings.Trips.FirstOrDefault(t => t.Id == open.Id) : null)) : null;

    public void Refresh()
    {
        var trips = services.Settings.Trips.OrderBy(t => t.Starts).ToList();
        Trips.Clear();
        foreach (var trip in trips)
            Trips.Add(new TripRow(trip, this, services));
        OnPropertyChanged(nameof(IsEmpty));
        Show(Open is { } open ? trips.FirstOrDefault(t => t.Id == open.Id) : trips.FirstOrDefault(t => t.Ends >= DateOnly.FromDateTime(DateTime.Today)) ?? trips.FirstOrDefault());
        NewFor ??= ForChoices[0];
    }

    /// <summary>Picks a trip by its id, e.g. from a gap the sweep found on Overview. Nothing changes when it is gone.</summary>
    public void OpenTrip(string id)
    {
        if (services.Settings.Trips.FirstOrDefault(t => t.Id == id) is { } trip)
            Show(trip);
    }

    internal void Show(Trip? trip)
    {
        Open = trip;
        Days.Clear();
        Gaps.Clear();
        if (trip is not null)
        {
            for (var day = trip.Starts; day <= trip.Ends; day = day.AddDays(1))
            {
                var legs = Webignite.Core.Travel.Trips.InOrder(trip).Where(l => l.Date == day).Select(l => new LegRow(l, this)).ToList();
                Days.Add(new TripDayRow(Webignite.Core.Travel.Trips.Day(day), legs));
            }
            foreach (var gap in Webignite.Core.Travel.Trips.Gaps(trip))
                Gaps.Add(gap.Text);
            LegDate ??= trip.Starts.ToDateTime(TimeOnly.MinValue);
        }
        ShowTravellers(trip);
        OnPropertyChanged(nameof(HasGaps));
        foreach (var row in Trips)
            row.IsOpen = row.Id == trip?.Id;
    }

    private void ShowTravellers(Trip? trip)
    {
        Travellers.Clear();
        var profiles = services.Settings.TravelProfiles;
        if (trip is not null)
            foreach (var profile in TravelProfiles.OnTrip(trip, profiles))
            {
                var warning = TravelProfiles.Check(profile, trip);
                if (warning is not null)
                    Gaps.Add(warning.Text);
                Travellers.Add(new TravellerRow(profile, warning, trip.For is { } f && profile.PrincipalId == f, this));
            }
        AddableTravellers = trip is null ? [] : [.. profiles.Where(p => !Travellers.Any(t => t.Profile.Id == p.Id)).Select(p => new Choice<string>(p.Name, p.Id))];
        TravellerToAdd = AddableTravellers.FirstOrDefault();
        OnPropertyChanged(nameof(HasTravellers));
        OnPropertyChanged(nameof(CanAddTraveller));
    }

    [RelayCommand]
    private void AddTraveller()
    {
        if (Open is not { } trip || TravellerToAdd is not { } pick)
            return;
        Save(trip with { Travellers = [.. trip.Travellers.Where(t => t != pick.Value), pick.Value] });
        services.OfferUndo($"Added {pick.Label} to {trip.Name}", () =>
        {
            if (services.Settings.Trips.FirstOrDefault(t => t.Id == trip.Id) is { } now)
                Save(now with { Travellers = [.. now.Travellers.Where(t => t != pick.Value)] });
        });
    }

    internal void RemoveTraveller(TravelProfile profile)
    {
        if (Open is not { } trip || !trip.Travellers.Contains(profile.Id))
            return;
        Save(trip with { Travellers = [.. trip.Travellers.Where(t => t != profile.Id)] });
        services.OfferUndo($"Took {profile.Name} off {trip.Name}", () =>
        {
            if (services.Settings.Trips.FirstOrDefault(t => t.Id == trip.Id) is { } now)
                Save(now with { Travellers = [.. now.Travellers, profile.Id] });
        });
    }

    /// <summary>What a traveller's Copy to booking offers: each detail a booking asks for, the numbers read from the password store when picked.</summary>
    public IReadOnlyList<MenuLine> CopyMenu(TravelProfile profile)
    {
        var lines = new List<MenuLine>();
        void Plain(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                lines.Add(new($"{label}: {value}", () => CopyText(value.Trim(), false, label)));
        }
        void Secret(string label, string name)
        {
            if (services.Secrets.Read(name) is { Length: > 0 } number)
                lines.Add(new($"{label}: {TravelProfiles.Masked(number)}", () => CopyText(services.Secrets.Read(name) ?? "", true, label))
                    { Tip = "Copied to paste once; Windows keeps it out of clipboard history, and it is cleared soon after" });
        }
        Plain("Name on passport", profile.PassportName ?? profile.Name);
        Secret("Passport number", TravelProfiles.PassportSecret(profile));
        Plain("Passport country", profile.PassportCountry);
        Plain("Passport expiry", profile.PassportExpires?.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture));
        foreach (var card in profile.Cards)
            Secret(card.Name.Length > 0 ? card.Name : TravelProfiles.CardLabel(card.Kind), TravelProfiles.CardSecret(profile, card));
        Plain("Seat", profile.Seat == SeatChoice.None ? null : profile.Seat.ToString());
        Plain("Dietary needs", profile.Dietary);
        Plain("Hotel preferences", profile.Hotels);
        if (lines.Count == 0)
            lines.Add(new("Nothing written down yet"));
        return lines;
    }

    private void CopyText(string text, bool secret, string label)
    {
        if (Copy is null || text.Length == 0)
            return;
        Copy(text, secret).Forget("Copying for a booking", tell: true);
        Message = $"Copied the {label.ToLowerInvariant()}" + (secret ? ". It is cleared from the clipboard soon." : ".");
    }

    private void Save(Trip trip)
    {
        var all = services.Settings.Trips;
        services.Settings.Trips = [.. all.Where(t => t.Id != trip.Id), trip];
        Open = trip;
        Refresh();
    }

    [RelayCommand]
    private void AddTrip()
    {
        if (NewName.Trim().Length == 0 || NewStarts is not { } starts)
        {
            Message = "Give the trip a name and the day it starts.";
            return;
        }
        var start = DateOnly.FromDateTime(starts);
        var end = NewEnds is { } e && DateOnly.FromDateTime(e) >= start ? DateOnly.FromDateTime(e) : start;
        Save(new Trip { Id = Trip.NewId(), Name = NewName.Trim(), Starts = start, Ends = end, For = NewFor?.Value });
        NewName = Message = "";
        NewStarts = NewEnds = null;
    }

    internal void RemoveTrip(Trip trip)
    {
        var before = services.Settings.Trips;
        services.Settings.Trips = [.. before.Where(t => t.Id != trip.Id)];
        Open = null;
        Refresh();
        services.OfferUndo($"Took the trip {trip.Name} off", () =>
        {
            services.Settings.Trips = before;
            Refresh();
        });
    }

    private static TimeOnly? Time(string typed) =>
        TimeOnly.TryParseExact(typed.Trim(), ["H:mm", "HH:mm", "HHmm", "%H"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    private static string? Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    [RelayCommand]
    private void AddLeg()
    {
        if (Open is not { } trip || LegTitle.Trim().Length == 0 || LegDate is not { } date)
        {
            Message = "Say what it is and on which day.";
            return;
        }
        var leg = new Leg
        {
            Id = Leg.NewId(), Kind = LegKindPicked.Value, Title = LegTitle.Trim(), Date = DateOnly.FromDateTime(date),
            Starts = Time(LegStarts), Ends = Time(LegEnds), EndDate = LegUntil is { } until ? DateOnly.FromDateTime(until) : null,
            From = Blank(LegFrom), To = Blank(LegTo), Provider = Blank(LegProvider), Reference = Blank(LegReference), Electric = LegElectric,
        };
        Save(trip with { Legs = [.. trip.Legs, leg] });
        LegTitle = LegStarts = LegEnds = LegFrom = LegTo = LegProvider = LegReference = Message = "";
        LegUntil = null;
        LegElectric = false;
    }

    internal void RemoveLeg(Leg leg)
    {
        if (Open is not { } trip)
            return;
        Save(trip with { Legs = [.. trip.Legs.Where(l => l.Id != leg.Id)] });
        services.OfferUndo($"Took {leg.Title} off the trip", () =>
        {
            if (services.Settings.Trips.FirstOrDefault(t => t.Id == trip.Id) is { } now)
                Save(now with { Legs = [.. now.Legs, leg] });
        });
    }

    /// <summary>Reads a pasted booking mail (subject on the first line) into the leg boxes, to check and add.</summary>
    [RelayCommand]
    private void ReadBooking()
    {
        var lines = BookingText.Trim().Split('\n', 2);
        if (lines[0].Trim().Length == 0)
            return;
        var leg = Webignite.Core.Travel.Trips.FromBooking(lines[0], lines.Length > 1 ? lines[1] : "", null, DateOnly.FromDateTime(DateTime.Today));
        LegKindPicked = Kinds.First(k => k.Value == leg.Kind);
        LegTitle = leg.Title;
        LegDate = leg.Date.ToDateTime(TimeOnly.MinValue);
        LegStarts = leg.Starts?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
        LegReference = leg.Reference ?? "";
        BookingText = "";
        Message = "Read from the booking. Check the boxes, add where from and to, then Add.";
    }

    /// <summary>Keeps a file (an e-ticket, a confirmation PDF) with a leg, by its place on this PC.</summary>
    internal void AddFile(Leg leg, string path)
    {
        if (Open is { } trip)
            Save(Webignite.Core.Travel.Trips.WithFile(trip, leg.Id, path));
    }

    internal void OpenFile(string path) => FileOpening.Open(services, path, Path.GetFileName(path));

    /// <summary>
    /// Puts a leg in the diary of whoever the trip is for (or no diary in particular), with Undo. Asked twice, it
    /// says it's there already.
    /// </summary>
    internal void AddToDiary(Leg leg) => Message = TripLegs.AddToDiary(services, leg, Open?.For) ?? "";

    /// <summary>A leg's right-click menu: into the diary, its booking file, and Remove.</summary>
    /// <summary>A trip's right-click menu in the list: open it, or take it off (with Undo).</summary>
    public IReadOnlyList<MenuLine> TripMenu(Trip trip) =>
    [
        new("Open", () => Show(trip)),
        new("Remove the trip", () => RemoveTrip(trip)) { Tip = "Take the trip off, with Undo" },
    ];

    public IReadOnlyList<MenuLine> LegMenu(Leg leg)
    {
        var lines = new List<MenuLine> { new("Add to the diary", () => AddToDiary(leg)) { Tip = "An entry on its day and time, with where and the reference. A note lets you take it out again." } };
        if (leg.Files.Count == 1)
            lines.Add(new("Open the booking file", () => OpenFile(leg.Files[0])) { Tip = leg.Files[0] });
        else if (leg.Files.Count > 1)
            lines.Add(new("Open a booking file") { Items = [.. leg.Files.Select(f => new MenuLine(Path.GetFileName(f), () => OpenFile(f)))] });
        lines.Add(MenuLine.Separator);
        lines.Add(new("Remove", () => RemoveLeg(leg)));
        return lines;
    }

    /// <summary>The travel document for the open trip, as a PDF.</summary>
    public byte[]? MakeDocument()
    {
        if (Open is not { } trip)
            return null;
        var who = Webignite.Core.People.WhoFor.Person(services.Team(), trip.For)?.Name;
        var subtitle = (who is null ? "" : who + ", ") + $"{Webignite.Core.Travel.Trips.Day(trip.Starts)} to {Webignite.Core.Travel.Trips.Day(trip.Ends)}";
        return Webignite.Tools.TravelPdfMaker.Make(trip.Name, subtitle, Webignite.Core.Travel.Trips.Document(trip));
    }

    public string DocumentName => $"Travel, {Open?.Name}.pdf";
}

public sealed partial class TripRow(Trip trip, TripsViewModel owner, AppServices services) : ObservableObject
{
    public string Id => trip.Id;
    public string Name => trip.Name;
    public string When => $"{trip.Starts:d MMM} to {trip.Ends:d MMM}" + (Webignite.Core.People.WhoFor.Person(services.Team(), trip.For)?.Name is { } who ? " · " + who : "");
    public int Gaps { get; } = Webignite.Core.Travel.Trips.Gaps(trip).Count;
    public bool HasGaps => Gaps > 0;
    public string GapsText => Webignite.Core.Wording.Count(Gaps, "gap");

    [ObservableProperty] public partial bool IsOpen { get; set; }

    [RelayCommand]
    private void Pick() => owner.Show(trip);

    [RelayCommand]
    private void Remove() => owner.RemoveTrip(trip);

    public IReadOnlyList<MenuLine> Menu() => owner.TripMenu(trip);
}

public sealed record TripDayRow(string Day, IReadOnlyList<LegRow> Legs)
{
    public bool IsEmpty => Legs.Count == 0;
}

public sealed partial class LegRow(Leg leg, TripsViewModel owner)
{
    public Leg Leg => leg;
    public string Line => Webignite.Core.Travel.Trips.Line(leg);
    public string Icon => leg.Kind switch
    {
        LegKind.Train => "Train",
        LegKind.Flight => "Plane",
        LegKind.Hotel => "Bed",
        LegKind.Car or LegKind.Taxi => "Car",
        LegKind.EvCharging => "Plug",
        LegKind.Restaurant => "Utensils",
        _ => "MapPin",
    };
    public IReadOnlyList<string> Files => leg.Files;
    public bool HasFiles => leg.Files.Count > 0;

    [RelayCommand]
    private void Remove() => owner.RemoveLeg(leg);

    [RelayCommand]
    private void OpenFile(string path) => owner.OpenFile(path);
}

/// <summary>Someone on the trip: their profile summary, a passport warning, Copy to booking, and Remove for one added.</summary>
public sealed partial class TravellerRow(TravelProfile profile, PassportWarning? warning, bool isMain, TripsViewModel owner)
{
    public TravelProfile Profile => profile;
    public string Name => profile.Name;
    public string Summary => TravelProfiles.Summary(profile);
    public string Warning => warning?.Text ?? "";
    public bool HasWarning => warning is not null;
    public bool CanRemove => !isMain;

    /// <summary>Copy to booking's menu, made when asked for.</summary>
    public IReadOnlyList<MenuLine> CopyMenu() => owner.CopyMenu(profile);

    [RelayCommand]
    private void Remove() => owner.RemoveTraveller(profile);
}
