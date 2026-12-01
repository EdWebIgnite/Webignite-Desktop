using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// The first-run card (<see cref="FirstRun"/>): the first time Webignite opens on real data with nothing in it, it
/// asks your name, who you work for (a diary each, and a family one if wanted), their time zone and yours, and your
/// working hours in their time. Or it offers the demo. Skip leaves things as they are; it doesn't come back either way.
/// </summary>
public sealed partial class MainFirstRunPart(AppServices services) : ObservableObject
{
    /// <summary>Whether the card is offered at all: set by the app as it starts, so tests and the screenshot tool open without it.</summary>
    public static bool OfferAtStart { get; set; }

    [ObservableProperty] public partial bool Showing { get; private set; }

    public void OfferIfNew()
    {
        // It asks who you work for, so it is one of the personal assistant tools; Webignite starts with its own welcome.
        if (OfferAtStart && services.Settings.PaTools && !services.IsDemo && !services.Settings.FirstRunDone && DemoLoader.IsEmpty(services))
            Show();
    }

    /// <summary>Shows the card, filled with what is saved now. For Settings and the screenshot tool too.</summary>
    public void Show()
    {
        var diaries = services.Settings.Diaries;
        var me = services.Team().Me;
        MyName = me is { Name: not "Me" } ? me.Name : "";
        WorkFor = string.Join(", ", diaries.Calendars.Where(c => !c.Family).Select(c => c.Name));
        FamilyDiary = diaries.Calendars.Count == 0 || diaries.Calendars.Any(c => c.Family);
        Start = diaries.WorkStart.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        End = diaries.WorkEnd.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        TheirZone = FirstRun.Zones.FirstOrDefault(z => z.Id == diaries.TheirZone);
        MyZone = FirstRun.Zones.FirstOrDefault(z => z.Id == diaries.MyZone);
        Message = "";
        Showing = true;
    }

    public IReadOnlyList<(string Id, string Name)> Zones => FirstRun.Zones;
    public IReadOnlyList<string> ZoneNames => [.. FirstRun.Zones.Select(z => z.Name)];

    [ObservableProperty] public partial string MyName { get; set; } = "";
    [ObservableProperty] public partial string WorkFor { get; set; } = "";
    [ObservableProperty] public partial bool FamilyDiary { get; set; }
    [ObservableProperty] public partial string Start { get; set; } = "";
    [ObservableProperty] public partial string End { get; set; } = "";
    [ObservableProperty] public partial (string Id, string Name) TheirZone { get; set; }
    [ObservableProperty] public partial (string Id, string Name) MyZone { get; set; }
    [ObservableProperty] public partial string Message { get; private set; } = "";

    /// <summary>The zones as names, for the two pick lists.</summary>
    public string TheirZoneName
    {
        get => TheirZone.Name ?? "";
        set => TheirZone = FirstRun.Zones.FirstOrDefault(z => z.Name == value);
    }

    public string MyZoneName
    {
        get => MyZone.Name ?? "";
        set => MyZone = FirstRun.Zones.FirstOrDefault(z => z.Name == value);
    }

    [RelayCommand]
    private void Save()
    {
        var (name, diaries, problem) = FirstRun.Read(new FirstRunAnswers
        {
            MyName = MyName, WorkFor = WorkFor, FamilyDiary = FamilyDiary, Start = Start, End = End,
            TheirZone = TheirZone.Id ?? "", MyZone = MyZone.Id ?? "",
        }, services.Settings.Diaries);
        if (problem is not null)
        {
            Message = problem;
            return;
        }
        var team = services.Team();
        services.Settings.Team = team with { Me = team.Me! with { Name = name! }, People = FirstRun.People(diaries!, team.People) };
        services.Settings.Diaries = diaries!;
        services.Settings.FirstRunDone = true;
        services.TodayChanged();
        Showing = false;
    }

    [RelayCommand]
    private void Skip()
    {
        services.Settings.FirstRunDone = true;
        Showing = false;
    }

    /// <summary>Opens the demo instead (Webignite restarts in it); the card comes back on real data next time.</summary>
    [RelayCommand]
    private void ShowDemo()
    {
        Showing = false;
        new SettingsDemoViewModel(services).SwitchCommand.Execute(null);
    }
}
