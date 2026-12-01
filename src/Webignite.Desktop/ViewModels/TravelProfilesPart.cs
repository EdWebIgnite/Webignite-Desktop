using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Renewals;
using Webignite.Core.Travel;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Travel profiles, on the Trips page when asked for (made only then): one for each person worked for and each family
/// member who travels, with their passport, cards, seat, food, airports, stations and hotels. Numbers go to Windows'
/// password store (<see cref="AppServices.Secrets"/>, on this PC only) and are shown masked; the rest is kept in
/// setting <c>travel-profiles</c>, shared. A passport's expiry keeps a renewal in step on Renewals.
/// </summary>
public sealed partial class TravelProfilesPart : ObservableObject
{
    private readonly AppServices services;
    private readonly Action changed;

    public TravelProfilesPart(AppServices services, Action changed)
    {
        this.services = services;
        this.changed = changed;
        Refresh();
    }

    public ObservableCollection<ProfileRow> Profiles { get; } = [];
    public bool IsEmpty => Profiles.Count == 0;

    [ObservableProperty] public partial string Message { get; set; } = "";

    public IReadOnlyList<Choice<string?>> PersonChoices =>
        [new("A family member", null), .. services.Team().People.Where(p => !p.Family).Select(p => new Choice<string?>(p.Name, p.Id))];

    public static IReadOnlyList<Choice<SeatChoice>> Seats { get; } = [new("No seat preference", SeatChoice.None), new("Aisle", SeatChoice.Aisle), new("Window", SeatChoice.Window)];
    public static IReadOnlyList<Choice<CardKind>> CardKinds { get; } = [.. Enum.GetValues<CardKind>().Select(k => new Choice<CardKind>(TravelProfiles.CardLabel(k), k))];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(IsEditing))]
    public partial string? EditingId { get; private set; }

    public bool IsEditing => EditingId is not null;
    public string FormTitle => IsEditing ? "Change " + Name : "Add a travel profile";

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial Choice<string?>? Person { get; set; }
    [ObservableProperty] public partial string PassportName { get; set; } = "";
    [ObservableProperty] public partial string PassportNumber { get; set; } = "";
    [ObservableProperty] public partial string PassportKept { get; set; } = "";
    [ObservableProperty] public partial string PassportCountry { get; set; } = "";
    [ObservableProperty] public partial DateTime? PassportExpires { get; set; }
    [ObservableProperty] public partial Choice<SeatChoice> Seat { get; set; } = Seats[0];
    [ObservableProperty] public partial string Dietary { get; set; } = "";
    [ObservableProperty] public partial string Airports { get; set; } = "";
    [ObservableProperty] public partial string Stations { get; set; } = "";
    [ObservableProperty] public partial string Hotels { get; set; } = "";
    [ObservableProperty] public partial string Notes { get; set; } = "";

    public ObservableCollection<CardEditRow> Cards { get; } = [];

    public string PassportHint => PassportKept.Length > 0 ? $"Kept: {PassportKept}" : "Passport number";

    partial void OnPassportKeptChanged(string value) => OnPropertyChanged(nameof(PassportHint));

    public void Refresh()
    {
        Profiles.Clear();
        foreach (var profile in services.Settings.TravelProfiles.OrderBy(p => p.PrincipalId is null).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
            Profiles.Add(new ProfileRow(profile, this));
        Person ??= PersonChoices[0];
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private void AddCard() => Cards.Add(new CardEditRow(TravelCard.NewId(), this));

    internal void RemoveCard(CardEditRow card) => Cards.Remove(card);

    public void Edit(TravelProfile profile)
    {
        EditingId = profile.Id;
        Name = profile.Name;
        Person = PersonChoices.FirstOrDefault(c => c.Value == profile.PrincipalId) ?? PersonChoices[0];
        PassportName = profile.PassportName ?? "";
        PassportNumber = "";
        PassportKept = TravelProfiles.Masked(services.Secrets.Read(TravelProfiles.PassportSecret(profile)));
        PassportCountry = profile.PassportCountry ?? "";
        PassportExpires = profile.PassportExpires?.ToDateTime(TimeOnly.MinValue);
        Seat = Seats.First(s => s.Value == profile.Seat);
        Dietary = profile.Dietary ?? "";
        Airports = profile.Airports ?? "";
        Stations = profile.Stations ?? "";
        Hotels = profile.Hotels ?? "";
        Notes = profile.Notes ?? "";
        Cards.Clear();
        foreach (var card in profile.Cards)
            Cards.Add(new CardEditRow(card.Id, this)
            {
                Kind = CardKinds.First(k => k.Value == card.Kind), Name = card.Name,
                Expires = card.Expires?.ToDateTime(TimeOnly.MinValue), Kept = TravelProfiles.Masked(services.Secrets.Read(TravelProfiles.CardSecret(profile, card))),
            });
        Message = "";
    }

    [RelayCommand]
    private void Clear()
    {
        EditingId = null;
        Name = PassportName = PassportNumber = PassportKept = PassportCountry = Dietary = Airports = Stations = Hotels = Notes = Message = "";
        PassportExpires = null;
        Seat = Seats[0];
        Person = PersonChoices[0];
        Cards.Clear();
    }

    private static string? Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    [RelayCommand]
    private void Save()
    {
        if (Name.Trim().Length == 0)
        {
            Message = "Say whose profile it is.";
            return;
        }
        var before = services.Settings.TravelProfiles;
        var old = EditingId is { } id ? before.FirstOrDefault(p => p.Id == id) : null;
        var principal = Person?.Value;
        var profile = new TravelProfile
        {
            Id = old?.Id ?? TravelProfile.NewId(),
            Name = Name.Trim(),
            PrincipalId = principal,
            For = principal ?? services.Team().People.FirstOrDefault(p => p.Family)?.Id,
            PassportName = Blank(PassportName),
            PassportCountry = Blank(PassportCountry),
            PassportExpires = PassportExpires is { } e ? DateOnly.FromDateTime(e) : null,
            Seat = Seat.Value,
            Dietary = Blank(Dietary),
            Airports = Blank(Airports),
            Stations = Blank(Stations),
            Hotels = Blank(Hotels),
            Notes = Blank(Notes),
            Cards = [.. Cards.Where(c => c.Name.Trim().Length > 0).Select(c => new TravelCard
            {
                Id = c.Id, Kind = c.Kind.Value, Name = c.Name.Trim(), Expires = c.Expires is { } x ? DateOnly.FromDateTime(x) : null,
            })],
        };
        if (PassportNumber.Trim().Length > 0)
            services.Secrets.Write(TravelProfiles.PassportSecret(profile), PassportNumber.Trim());
        foreach (var card in Cards.Where(c => c.Number.Trim().Length > 0 && c.Name.Trim().Length > 0))
            services.Secrets.Write(TravelProfiles.SecretName(profile.Id, card.Id), card.Number.Trim());
        services.Settings.TravelProfiles = [.. before.Where(p => p.Id != profile.Id), profile];
        var renewalsBefore = KeepPassport(profile);
        Clear();
        Refresh();
        changed();
        services.OfferUndo(old is null ? $"Added {profile.Name}'s travel profile" : $"Changed {profile.Name}'s travel profile", () =>
        {
            services.Settings.TravelProfiles = before;
            PutBack(renewalsBefore);
            Refresh();
            changed();
        });
    }

    // The passport's renewal kept in step (added, moved or taken off); returns the passport's renewal as it was, to put back.
    private (string Source, Renewal? Was) KeepPassport(TravelProfile profile)
    {
        var all = services.Store.ListRenewals();
        var source = TravelProfiles.PassportSource(profile);
        var was = all.FirstOrDefault(r => r.Source == source);
        var now = TravelProfiles.WithPassport(all, profile, DateTimeOffset.UtcNow).FirstOrDefault(r => r.Source == source);
        if (now is null && was is not null)
            services.Store.DeleteRenewal(was.Id);
        else if (now is not null && now != was)
            services.Store.SaveRenewal(now);
        services.AreasChanged?.Invoke(["renewals"]);
        return (source, was);
    }

    private void PutBack((string Source, Renewal? Was) before)
    {
        if (services.Store.ListRenewals().FirstOrDefault(r => r.Source == before.Source) is { } now)
            services.Store.DeleteRenewal(now.Id);
        if (before.Was is { } was)
            services.Store.SaveRenewal(was);
        services.AreasChanged?.Invoke(["renewals"]);
    }

    internal void Remove(TravelProfile profile)
    {
        var before = services.Settings.TravelProfiles;
        var secrets = new[] { TravelProfiles.PassportSecret(profile) }.Concat(profile.Cards.Select(c => TravelProfiles.CardSecret(profile, c)))
            .Select(name => (Name: name, Value: services.Secrets.Read(name))).Where(s => s.Value is not null).ToList();
        foreach (var (name, _) in secrets)
            services.Secrets.Delete(name);
        services.Settings.TravelProfiles = [.. before.Where(p => p.Id != profile.Id)];
        var renewal = KeepPassport(profile with { PassportExpires = null });
        Refresh();
        changed();
        services.OfferUndo($"Took {profile.Name}'s travel profile off", () =>
        {
            foreach (var (name, value) in secrets)
                services.Secrets.Write(name, value!);
            services.Settings.TravelProfiles = before;
            PutBack(renewal);
            Refresh();
            changed();
        });
    }
}

public sealed partial class ProfileRow(TravelProfile profile, TravelProfilesPart owner)
{
    public TravelProfile Profile => profile;
    public string Name => profile.Name;
    public string Summary => TravelProfiles.Summary(profile);

    [RelayCommand]
    private void Edit() => owner.Edit(profile);

    [RelayCommand]
    private void Remove() => owner.Remove(profile);
}

/// <summary>A card in the profile form: its kind, scheme, number (kept in the password store, shown masked) and expiry.</summary>
public sealed partial class CardEditRow(string id, TravelProfilesPart owner) : ObservableObject
{
    public string Id => id;
    [ObservableProperty] public partial Choice<CardKind> Kind { get; set; } = TravelProfilesPart.CardKinds[0];
    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Number { get; set; } = "";
    [ObservableProperty] public partial DateTime? Expires { get; set; }
    public string Kept { get; init; } = "";
    public string NumberHint => Kept.Length > 0 ? $"Kept: {Kept}" : "Number";

    [RelayCommand]
    private void Remove() => owner.RemoveCard(this);
}
