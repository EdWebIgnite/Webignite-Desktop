using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Settings, Diaries and hours, with the personal assistant tools off: your name, a diary per name, one time zone
/// and your working day, edited in place (<see cref="BusinessDiaries"/>).
/// </summary>
public sealed partial class SettingsDiariesViewModel : ObservableObject
{
    private readonly AppServices services;
    private readonly Action changed;

    public SettingsDiariesViewModel(AppServices services, Action changed)
    {
        this.services = services;
        this.changed = changed;
        MyName = Diaries = Start = End = ZoneName = "";
        Boxes = new("your diaries and hours", () => string.Join('\n', MyName, Diaries, Start, End, ZoneName));
        Refresh();
    }

    internal TypedBoxes Boxes { get; }

    /// <summary>Reads the saved name, diaries and hours again, unless something typed here isn't saved yet.</summary>
    public void Refresh() => Boxes.Read(() =>
    {
        var saved = BusinessDiaries.From(services.Me().Name is "Me" ? "" : services.Me().Name, services.Settings.Diaries, DateOnly.FromDateTime(DateTime.Today));
        MyName = nameRead = saved.MyName;
        Diaries = saved.Diaries;
        Start = saved.Start;
        End = saved.End;
        ZoneName = ZoneChoices.Zones.FirstOrDefault(z => z.Id == saved.Zone).Name ?? "";
    });

    private string nameRead = "";

    public IReadOnlyList<string> ZoneNames => [.. ZoneChoices.Zones.Select(z => z.Name)];

    [ObservableProperty] public partial string MyName { get; set; }
    [ObservableProperty] public partial string Diaries { get; set; }
    [ObservableProperty] public partial string Start { get; set; }
    [ObservableProperty] public partial string End { get; set; }
    [ObservableProperty] public partial string ZoneName { get; set; }
    [ObservableProperty] public partial string Message { get; private set; } = "";
    [ObservableProperty] public partial bool Problem { get; private set; }

    [RelayCommand]
    private void Save()
    {
        var zone = ZoneChoices.Zones.FirstOrDefault(z => z.Name == ZoneName).Id ?? "";
        var (name, diaries, problem) = BusinessDiaries.Read(new DiaryAnswers { MyName = MyName, Diaries = Diaries, Start = Start, End = End, Zone = zone }, services.Settings.Diaries);
        Problem = problem is not null;
        if (problem is not null)
        {
            Message = problem;
            return;
        }
        // The name only when it was changed here: it can be changed under Your organisation too.
        if (MyName.Trim() != nameRead)
        {
            var team = services.Team();
            services.Settings.Team = team with { Me = team.Me! with { Name = name! } };
        }
        var before = services.Settings.Diaries;
        services.Settings.Diaries = diaries!;
        services.GoogleDiaries.ForgetUnlinked();
        services.TodayChanged();
        nameRead = MyName.Trim();
        Boxes.Kept();
        var changes = BusinessDiaries.Changes(before, diaries!);
        Message = changes.Length > 0 ? "Saved. " + changes : "Saved.";
        changed();
        if (changes.Length > 0)
            services.OfferUndo(changes.TrimEnd('.'), () => PutBack(before));
    }

    // The diaries as they were, with their colours and Google calendars; the hours saved with them stay.
    private void PutBack(DiarySettings before)
    {
        services.Settings.Diaries = services.Settings.Diaries with { Calendars = before.Calendars };
        if (services.Google is { HasSavedSignIn: true })
            services.GoogleDiaries.ReadAsync(CancellationToken.None).Forget("Reading the diaries from Google");
        services.TodayChanged();
        Message = "";
        Refresh();
        changed();
    }
}
