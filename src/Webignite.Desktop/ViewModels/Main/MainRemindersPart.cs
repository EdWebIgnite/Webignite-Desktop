using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Reminders: a task or to-do due at a time and a calendar event starting at one are announced a little before, once
/// (rules in <see cref="Reminders"/>). Looked at each minute by <see cref="BackgroundJobs"/>. Each shows as a card in
/// the corner that stays until it's dealt with: Done, Snooze, Open, or put away. It is kept under the bell too, and is a
/// Windows notification when Ignis is behind other windows.
/// </summary>
public partial class MainViewModel
{
    // What is coming up, read every few minutes and as soon as anything stored has changed (a to-do ticked off, a
    // meeting moved, here or by an assistant), so a minute with nothing new is a glance at a short list.
    private IReadOnlyList<Reminder> coming = [];
    private DateTime comingReadAt = DateTime.MinValue;
    private (long, long) comingMark = (-1, -1);
    private static readonly TimeSpan ReadEvery = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LookAhead = TimeSpan.FromMinutes(20);

    /// <summary>The reminders on screen, newest last.</summary>
    public ObservableCollection<ReminderCard> ReminderCards { get; } = [];

    /// <summary>Shows the reminders whose time has come. Returns those shown, for trying it without a clock.</summary>
    public IReadOnlyList<Reminder> Remind(DateTime now)
    {
        var settings = services.Settings.Reminders;
        // The line on each card says how long is left, so it keeps up with the clock.
        foreach (var card in ReminderCards)
            card.Tell(now);
        if (!settings.On)
        {
            ReminderCards.Clear();
            return [];
        }
        var mark = services.Store.ChangeMark();
        if (mark != comingMark || now - comingReadAt >= ReadEvery || now < comingReadAt)
        {
            var today = DateOnly.FromDateTime(now);
            var names = services.Projects.Projects().ToDictionary(p => p.Id, p => p.Name);
            var me = services.Me().Id;
            // Events are read each time as well: one added a minute ago for ten minutes' time must not be missed.
            var events = Reminders.InPcTime(services.Store.ListEvents(today.AddDays(-1), today.AddDays(1)), services.Settings.Diaries.TheirZone, TimeZones.Pc);
            coming = Reminders.Upcoming(Reminders.ForMe(services.Projects.Mine(me), me, [.. new[] { services.Team().Me?.Id, services.Team().Partner?.Id }.OfType<string>()]), names, events,
                now, settings.MinutesBefore, LookAhead + ReadEvery, services.Store.ListTasks(), settings.Snoozed);
            // Done, deleted, or moved to another time since, on its page or by the other PC: its card goes too.
            foreach (var card in ReminderCards.Where(c => !StillStands(c.Reminder)).ToList())
                PutAway(card);
            comingReadAt = now;
            comingMark = mark;
        }
        var due = Reminders.Due(coming, now, settings.Shown);
        if (due.Count == 0)
            return due;
        var shown = Reminders.Remembered(settings.Shown, due, now);
        services.Settings.Reminders = settings with { Shown = shown, Snoozed = Reminders.StillSnoozed(settings.Snoozed, shown, now) };
        foreach (var reminder in due)
        {
            // One card a thing: a snooze that comes round replaces the card still showing for it.
            foreach (var old in ReminderCards.Where(c => c.Reminder.TargetId == reminder.TargetId).ToList())
                ReminderCards.Remove(old);
            var card = new ReminderCard(reminder, this, now);
            ReminderCards.Add(card);
            KeepNote(reminder.Title, card.Line, card.Open);
            services.NotifyWindows(reminder.Title, card.Line, card.Open);
        }
        if (WindowIsActive?.Invoke() != true)
            FlashTaskbar?.Invoke();
        return due;
    }

    private bool StillStands(Reminder reminder)
    {
        switch (reminder.Kind)
        {
            case ReminderKind.Task:
                return services.Projects.GetTask(reminder.TargetId) is { } task && Reminders.StillFor(reminder, task.Done, task.Due, task.DueTime);
            case ReminderKind.ToDo:
                return services.Store.ListTasks().FirstOrDefault(t => t.Id == reminder.TargetId) is { } todo && Reminders.StillFor(reminder, todo.Done, todo.Due, todo.DueTime);
            default:
                return services.Store.GetEvent(reminder.TargetId) is { } happening
                    && Reminders.StillFor(reminder, Reminders.InPcTime([happening], services.Settings.Diaries.TheirZone, TimeZones.Pc).First());
        }
    }

    internal void PutAway(ReminderCard card) => ReminderCards.Remove(card);

    // Ticks off the task or to-do from its reminder, with Undo.
    internal void TickOff(ReminderCard card)
    {
        PutAway(card);
        var reminder = card.Reminder;
        if (reminder.Kind == ReminderKind.Task)
        {
            if (services.Projects.GetTask(reminder.TargetId) is not { Done: false } before)
                return;
            TaskTicks.Tick(services, before.Id, true); // which offers its own Undo
        }
        else if (reminder.Kind == ReminderKind.ToDo)
        {
            if (services.Store.ListTasks().FirstOrDefault(t => t.Id == reminder.TargetId && !t.Done) is not { } todo)
                return;
            services.Store.ChangeTask(todo.Id, t => t with { Done = true, DoneAt = DateTimeOffset.UtcNow });
            ToDosChanged();
            services.OfferUndo($"Ticked off {todo.Title}", () =>
            {
                services.Store.ChangeTask(todo.Id, t => t with { Done = false, DoneAt = null });
                ToDosChanged();
            });
        }
    }

    private void ToDosChanged()
    {
        services.TodayChanged();
        services.AreasChanged?.Invoke(["todos"]);
    }

    // Puts the reminder off: said again after that long, once.
    internal void Snooze(ReminderCard card, int minutes, DateTime now)
    {
        PutAway(card);
        services.Settings.Reminders = Reminders.Snooze(services.Settings.Reminders, card.Reminder, now.AddMinutes(minutes));
    }

    // Opens what the reminder is about: the task in Planner, the to-do in the tasks drawer, or the day in the diary.
    internal void OpenReminder(Reminder reminder)
    {
        switch (reminder.Kind)
        {
            case ReminderKind.Task:
                services.Go.ProjectTask(reminder.TargetId);
                break;
            case ReminderKind.ToDo:
                services.Go.EditToDo(reminder.TargetId);
                break;
            default:
                services.Go.Diary(DateOnly.FromDateTime(reminder.At));
                break;
        }
    }
}

/// <summary>A reminder on screen: what is due and when, with Done (tasks and to-dos), Snooze, Open and put away.</summary>
public sealed partial class ReminderCard : ObservableObject
{
    private readonly MainViewModel main;

    public ReminderCard(Reminder reminder, MainViewModel main, DateTime now)
    {
        Reminder = reminder;
        this.main = main;
        Tell(now);
    }

    public Reminder Reminder { get; }
    public string Title => Reminder.Title;

    /// <summary>"Due at 14:00, in 10 minutes · Bosveld Builders new website".</summary>
    [ObservableProperty] public partial string Line { get; private set; } = "";

    public bool CanTickOff => Reminder.IsTask;

    /// <summary>Snooze's choices, each doing it for this card.</summary>
    public IReadOnlyList<SnoozeChoice> Snoozes => field ??= [.. Reminders.Snoozes.Select(m => new SnoozeChoice(m, Reminders.SnoozeLabel(m), new RelayCommand(() => Snooze(m))))];

    internal void Tell(DateTime now) => Line = Reminders.Text(Reminder, now, CultureInfo.CurrentCulture);

    [RelayCommand]
    private void TickOff() => main.TickOff(this);

    internal void Snooze(int minutes) => main.Snooze(this, minutes, DateTime.Now);

    [RelayCommand]
    internal void Open()
    {
        main.PutAway(this);
        main.OpenReminder(Reminder);
    }

    [RelayCommand]
    private void PutAway() => main.PutAway(this);
}

/// <summary>How long Snooze puts a reminder off: "In 5 minutes".</summary>
public sealed record SnoozeChoice(int Minutes, string Label, System.Windows.Input.ICommand Command)
{
    public override string ToString() => Label;
}
