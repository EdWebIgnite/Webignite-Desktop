using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Alerts;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Settings, Reminders and sweeps, Morning sweep: whether it runs, at what time and on which days, which steps it
/// does, and Run the morning sweep now. Each change is saved at once (setting <c>morning-sweep-settings</c>).
/// </summary>
public sealed partial class SettingsMorningSweepViewModel : ObservableObject
{
    private readonly AppServices services;

    public SettingsMorningSweepViewModel(AppServices services)
    {
        this.services = services;
        var culture = CultureInfo.CurrentCulture;
        Days = [.. MorningSweepSchedule.Week.Select(d => new MorningDayChoice(culture.DateTimeFormat.GetAbbreviatedDayName(d), d, this))];
    }

    private MorningSweepSettings Settings
    {
        get => services.Settings.MorningSweep;
        set
        {
            services.Settings.MorningSweep = value;
            OnPropertyChanged(nameof(Next));
        }
    }

    public bool On
    {
        get => Settings.On;
        set => Settings = Settings with { On = value };
    }

    /// <summary>The time as typed, "08:00". Saved when it can be read.</summary>
    public string Time
    {
        get => field ??= Settings.At.ToString("HH:mm", CultureInfo.InvariantCulture);
        set
        {
            field = value;
            if (MorningSweepSchedule.ReadTime(value) is { } time)
            {
                Settings = Settings with { At = time };
                Message = "";
            }
            else
                Message = "Type a time such as 08:00.";
        }
    }

    public IReadOnlyList<MorningDayChoice> Days { get; }

    internal bool Runs(DayOfWeek day) => Settings.Days.Contains(day);

    internal void SetDay(DayOfWeek day, bool on) =>
        Settings = Settings with { Days = [.. MorningSweepSchedule.Week.Where(d => d == day ? on : Settings.Days.Contains(d))] };

    public bool SortInbox
    {
        get => Settings.SortInbox;
        set => Settings = Settings with { SortInbox = value };
    }

    public bool GoneQuiet
    {
        get => Settings.GoneQuiet;
        set => Settings = Settings with { GoneQuiet = value };
    }

    /// <summary>Days with no answer before a sent mail counts as gone quiet, 1 to 14.</summary>
    public decimal? QuietAfterDays
    {
        get => Settings.QuietAfterDays;
        set
        {
            // Emptied to type another number: the saved one stays until there is one.
            if (value is { } days)
                Settings = Settings with { QuietAfterDays = (int)Math.Clamp(days, 1, Webignite.Core.Mail.Unanswered.LookBackDays) };
        }
    }

    public bool DiaryCheck
    {
        get => Settings.DiaryCheck;
        set => Settings = Settings with { DiaryCheck = value };
    }

    public bool Receipts
    {
        get => Settings.Receipts;
        set => Settings = Settings with { Receipts = value };
    }

    public bool KeepInTouch
    {
        get => Settings.KeepInTouch;
        set => Settings = Settings with { KeepInTouch = value };
    }

    public bool MeetingBriefs
    {
        get => Settings.MeetingBriefs;
        set => Settings = Settings with { MeetingBriefs = value };
    }

    /// <summary>"Next morning sweep tomorrow at 08:00", or why there is none.</summary>
    public string Next => MorningSweepSchedule.Next(Settings, services.Settings.MorningLastRun, DateTimeOffset.Now) is { } next
        ? $"Next morning sweep {(next.Date == DateTime.Today ? "today" : next.Date == DateTime.Today.AddDays(1) ? "tomorrow" : next.ToString("dddd", CultureInfo.CurrentCulture))} at {next.ToString("t", CultureInfo.CurrentCulture)}."
        : "The morning sweep is off.";

    [ObservableProperty] public partial string Message { get; set; } = "";

    [ObservableProperty] public partial bool Running { get; private set; }

    /// <summary>Runs it now, whatever ran today; what it did is on My day.</summary>
    [RelayCommand]
    private async Task RunNow()
    {
        Running = true;
        Message = "Running the morning sweep…";
        try
        {
            await services.MorningSweep.RunNowAsync();
            var result = services.Settings.Morning;
            Message = MorningLines.HasAnything(result) ? "Done: see Your morning on My day." : "Done: nothing needs you from it.";
        }
        catch
        {
            // The app says what went wrong; this line mustn't go on saying it is running.
            Message = "It stopped before the end.";
            throw;
        }
        finally
        {
            Running = false;
            OnPropertyChanged(nameof(Next));
        }
    }

    [RelayCommand]
    private void OpenMyDay() => services.Go.MyTasks();
}

/// <summary>One day of the week as a tick box in the morning sweep's card.</summary>
public sealed class MorningDayChoice(string name, DayOfWeek day, SettingsMorningSweepViewModel owner)
{
    public string Name => name;

    public bool IsOn
    {
        get => owner.Runs(day);
        set => owner.SetDay(day, value);
    }
}
