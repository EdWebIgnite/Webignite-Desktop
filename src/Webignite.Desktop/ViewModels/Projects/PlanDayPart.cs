using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// My day's Plan my day, made only when clicked: times for the tasks due soon in today's free time, or tomorrow's
/// (<see cref="DayPlan"/>), as a preview ("09:30–10:00 Chase Ashby invoice") to take lines off. Put these in the
/// diary makes a private task block for each, linked to its task, with Undo; nothing goes in before that.
/// </summary>
public sealed partial class PlanDayPart : ObservableObject
{
    private readonly AppServices services;
    private readonly Action closed;

    public PlanDayPart(AppServices services, Action closed)
    {
        this.services = services;
        this.closed = closed;
        // Today while there is working time left; otherwise the next working day.
        var today = PlannerPicks.Today;
        var now = PlannerPicks.TheirNow(services);
        Day = DateOnly.FromDateTime(now) <= today && DayPlan.TimeLeftToday(TimeOnly.FromDateTime(now), services.Settings.Diaries.WorkEnd)
            ? today : MeetingBriefs.NextWorkingDay(today);
        Suggest();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToday), nameof(IsNext), nameof(Heading))]
    public partial DateOnly Day { get; private set; }

    public bool IsToday => Day == PlannerPicks.Today;
    public bool IsNext => !IsToday;
    public string NextLabel => MeetingBriefs.NextWorkingDay(PlannerPicks.Today) == PlannerPicks.Today.AddDays(1) ? "Tomorrow"
        : MeetingBriefs.NextWorkingDay(PlannerPicks.Today).ToString("dddd", System.Globalization.CultureInfo.CurrentCulture);
    public string Heading => IsToday ? "Plan for today" : "Plan for " + NextLabel.ToLowerInvariant();

    public ObservableCollection<PlanSlotRow> Rows { get; } = [];
    public bool HasRows => Rows.Count > 0;

    [ObservableProperty] public partial string NoRoom { get; private set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial string Hours { get; private set; } = "";

    [RelayCommand]
    private void PlanToday()
    {
        Day = PlannerPicks.Today;
        Suggest();
    }

    [RelayCommand]
    private void PlanNext()
    {
        Day = MeetingBriefs.NextWorkingDay(PlannerPicks.Today);
        Suggest();
    }

    /// <summary>Works the times out again from the diaries and tasks as they are now.</summary>
    [RelayCommand]
    public void Suggest()
    {
        var facts = PlannerPicks.Plan(services, Day);
        var plan = DayPlan.Suggest(facts);
        Rows.Clear();
        foreach (var slot in plan.Slots)
            Rows.Add(new PlanSlotRow(slot, this));
        OnPropertyChanged(nameof(HasRows));
        NoRoom = plan.NoRoom.Count == 0 ? "" : "No room for: " + string.Join(", ", plan.NoRoom.Take(4).Select(t => t.Title)) + (plan.NoRoom.Count > 4 ? $" and {plan.NoRoom.Count - 4} more" : "") + ".";
        var diaries = services.Settings.Diaries;
        Hours = $"Between {facts.WorkStart:HH\\:mm} and {facts.WorkEnd:HH\\:mm} {Diaries.Label(diaries.TheirZone)}, around the meetings, half an hour a task unless it says how long.";
        Message = plan.Slots.Count == 0 && plan.NoRoom.Count == 0 ? "Nothing is due soon that needs a time." : "";
    }

    internal void Remove(PlanSlotRow row)
    {
        Rows.Remove(row);
        OnPropertyChanged(nameof(HasRows));
    }

    /// <summary>A private block in the diary for each line, linked to its task, with Undo.</summary>
    [RelayCommand]
    private async Task PutInDiary()
    {
        if (Rows.Count == 0)
            return;
        var blocks = Rows.Select(r => DayPlan.Block(r.Slot)).ToList();
        var (made, problem) = await services.GoogleDiaries.AddAsync(blocks, [], $"Put {Webignite.Core.Wording.Count(blocks.Count, "task block")} in the diary");
        Message = problem ?? $"{Webignite.Core.Wording.Count(made.Count, "task block")} in the diary for {Webignite.Core.Wording.Day(Day, PlannerPicks.Today)}. Undo takes them out again.";
        if (made.Count > 0)
            Rows.Clear();
        OnPropertyChanged(nameof(HasRows));
    }

    [RelayCommand]
    private void Close() => closed();
}

/// <summary>A suggested time for a task: "09:30–10:00 Chase Ashby invoice", and a cross to leave it out.</summary>
public sealed partial class PlanSlotRow(PlannedSlot slot, PlanDayPart part)
{
    public PlannedSlot Slot => slot;
    public string Time => slot.Start.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) + "–" + slot.End.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    public string Title => slot.Title;
    public string Line => DayPlan.Line(slot);

    [RelayCommand]
    private void Remove() => part.Remove(this);
}
