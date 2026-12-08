using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Settings, Diaries and hours, with the personal assistant tools off: your name, a diary per name, one time zone
/// and your working day, edited in place (<see cref="BusinessDiaries"/>). The assistant's welcome card, with "who you
/// work for" and a family diary, is for the personal assistant tools only.
/// </summary>
public sealed partial class SettingsDiariesViewModel : ObservableObject
{
    private readonly AppServices services;
    private readonly Action changed;

    public SettingsDiariesViewModel(AppServices services, Action changed)
    {
        this.services = services;
        this.changed = changed;
        var saved = BusinessDiaries.From(services.Me().Name is "Me" ? "" : services.Me().Name, services.Settings.Diaries, DateOnly.FromDateTime(DateTime.Today));
        MyName = saved.MyName;
        Diaries = saved.Diaries;
        Start = saved.Start;
        End = saved.End;
        ZoneName = FirstRun.Zones.FirstOrDefault(z => z.Id == saved.Zone).Name ?? "";
    }

    public IReadOnlyList<string> ZoneNames => [.. FirstRun.Zones.Select(z => z.Name)];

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
        var zone = FirstRun.Zones.FirstOrDefault(z => z.Name == ZoneName).Id ?? "";
        var (name, diaries, problem) = BusinessDiaries.Read(new DiaryAnswers { MyName = MyName, Diaries = Diaries, Start = Start, End = End, Zone = zone }, services.Settings.Diaries);
        Problem = problem is not null;
        if (problem is not null)
        {
            Message = problem;
            return;
        }
        var team = services.Team();
        services.Settings.Team = team with { Me = team.Me! with { Name = name! } };
        services.Settings.Diaries = diaries!;
        services.TodayChanged();
        Message = "Saved.";
        changed();
    }
}
