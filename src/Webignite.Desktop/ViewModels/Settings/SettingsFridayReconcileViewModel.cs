using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Alerts;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Settings, Reminders and sweeps, Friday reconcile: whether it runs, on which day and at what time, which steps it
/// does, and Run the reconcile now. Each change is saved at once (setting <c>friday-reconcile-settings</c>).
/// </summary>
public sealed partial class SettingsFridayReconcileViewModel(AppServices services) : ObservableObject
{
    private FridayReconcileSettings Settings
    {
        get => services.Settings.FridayReconcile;
        set
        {
            services.Settings.FridayReconcile = value;
            OnPropertyChanged(nameof(Next));
        }
    }

    public bool On
    {
        get => Settings.On;
        set => Settings = Settings with { On = value };
    }

    /// <summary>The days as the PC's region names them, Monday first.</summary>
    public IReadOnlyList<string> DayNames { get; } =
        [.. MorningSweepSchedule.Week.Select(d => CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(d))];

    /// <summary>Which of <see cref="DayNames"/> it runs on.</summary>
    public int DayIndex
    {
        get => MorningSweepSchedule.Week.ToList().IndexOf(Settings.Day);
        set
        {
            if (value >= 0 && value < MorningSweepSchedule.Week.Count)
                Settings = Settings with { Day = MorningSweepSchedule.Week[value] };
        }
    }

    /// <summary>The time as typed, "15:00". Saved when it can be read.</summary>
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
                Message = "Type a time such as 15:00.";
        }
    }

    public bool Receipts
    {
        get => Settings.Receipts;
        set => Settings = Settings with { Receipts = value };
    }

    public bool Companies
    {
        get => Settings.Companies;
        set => Settings = Settings with { Companies = value };
    }

    public bool Categories
    {
        get => Settings.Categories;
        set => Settings = Settings with { Categories = value };
    }

    public bool Chase
    {
        get => Settings.Chase;
        set => Settings = Settings with { Chase = value };
    }

    public bool Budgets
    {
        get => Settings.Budgets;
        set => Settings = Settings with { Budgets = value };
    }

    public bool MoneyIn
    {
        get => Settings.MoneyIn;
        set => Settings = Settings with { MoneyIn = value };
    }

    public bool Summary
    {
        get => Settings.Summary;
        set => Settings = Settings with { Summary = value };
    }

    /// <summary>"Next reconcile Friday at 15:00", or why there is none.</summary>
    public string Next => FridayReconcile.Next(Settings, services.Settings.FridayLastRun, DateTimeOffset.Now) is { } next
        ? $"Next reconcile {(next.Date == DateTime.Today ? "today" : next.Date == DateTime.Today.AddDays(1) ? "tomorrow" : next.ToString("dddd d MMMM", CultureInfo.CurrentCulture))} at {next.ToString("t", CultureInfo.CurrentCulture)}."
        : "The Friday reconcile is off.";

    [ObservableProperty] public partial string Message { get; set; } = "";

    [ObservableProperty] public partial bool Running { get; private set; }

    /// <summary>Runs it now, whatever ran this week; what it did is on My day.</summary>
    [RelayCommand]
    private async Task RunNow()
    {
        Running = true;
        Message = "Running the reconcile…";
        try
        {
            await services.FridayReconcile.RunNowAsync();
            Message = "Done: see Your Friday reconcile on My day.";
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
