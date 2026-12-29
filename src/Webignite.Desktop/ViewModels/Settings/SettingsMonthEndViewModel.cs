using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Alerts;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Settings, Reminders and sweeps, Month-end: whether it runs, on which day of the month and at what time, which steps
/// it does, each company's accountant (set under Companies), and Run now for last month. Each change is
/// saved at once (setting <c>month-end-settings</c>).
/// </summary>
public sealed partial class SettingsMonthEndViewModel(AppServices services, Action openPeople) : ObservableObject
{
    private MonthEndSettings Settings
    {
        get => services.Settings.MonthEnd;
        set
        {
            services.Settings.MonthEnd = value;
            OnPropertyChanged(nameof(Next));
            OnPropertyChanged(nameof(OnADay));
        }
    }

    public bool On
    {
        get => Settings.On;
        set => Settings = Settings with { On = value };
    }

    public IReadOnlyList<string> Rules { get; } = ["The first working day", "A day of the month"];

    public int RuleIndex
    {
        get => (int)Settings.Rule;
        set
        {
            if (value is 0 or 1)
                Settings = Settings with { Rule = (MonthEndDay)value };
        }
    }

    public bool OnADay => Settings.Rule == MonthEndDay.DayOfMonth;

    /// <summary>The day of the month as typed, "3". Saved when it is 1 to 31.</summary>
    public string Day
    {
        get => field ??= Settings.DayOfMonth.ToString(CultureInfo.InvariantCulture);
        set
        {
            field = value;
            if (int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var day) && day is >= 1 and <= 31)
            {
                Settings = Settings with { DayOfMonth = day };
                Message = "";
            }
            else
                Message = "Type a day of the month from 1 to 31.";
        }
    }

    /// <summary>The time as typed, "09:00". Saved when it can be read.</summary>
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
                Message = "Type a time such as 09:00.";
        }
    }

    public bool Pack
    {
        get => Settings.Pack;
        set => Settings = Settings with { Pack = value };
    }

    public bool Missing
    {
        get => Settings.Missing;
        set => Settings = Settings with { Missing = value };
    }

    public bool Tidy
    {
        get => Settings.Tidy;
        set => Settings = Settings with { Tidy = value };
    }

    public bool Accountant
    {
        get => Settings.Accountant;
        set => Settings = Settings with { Accountant = value };
    }

    /// <summary>Each company's accountant and where its packs go: "Mercer Studio Ltd: Hannah Lowe".</summary>
    public IReadOnlyList<string> Accountants => services.Settings.Companies.Companies.Count == 0
        ? ["No companies yet: add them under Companies."]
        : [.. services.Settings.Companies.Companies.Select(c => $"{c.Name}: " + (c.AccountantEmail is { Length: > 0 } email ? $"{c.AccountantName ?? email}, {email}" : "no accountant yet"))];

    /// <summary>"Next month-end Tuesday 1 December at 09:00, for November", or why there is none.</summary>
    public string Next => MonthEnd.Next(Settings, DateTimeOffset.Now, services.Settings.MonthEndLast) is { } next
        ? $"Next month-end {next.ToString("dddd d MMMM", CultureInfo.CurrentCulture)} at {next.ToString("t", CultureInfo.CurrentCulture)}, for {next.Date.AddMonths(-1).ToString("MMMM", CultureInfo.CurrentCulture)}."
        : "The month-end is off.";

    [ObservableProperty] public partial string Message { get; set; } = "";

    [ObservableProperty] public partial bool Running { get; private set; }

    /// <summary>Runs it now for the month just ended, whatever ran before; what it did is on My day.</summary>
    [RelayCommand]
    private async Task RunNow()
    {
        Running = true;
        Message = "Running the month-end…";
        try
        {
            await services.MonthEnd.RunNowAsync();
            Message = "Done: see Your month-end on My day.";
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

    [RelayCommand]
    private void OpenPeople() => openPeople();
}
