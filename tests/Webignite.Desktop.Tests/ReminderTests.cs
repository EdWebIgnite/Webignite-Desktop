using Webignite.Core.Calendar;
using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Reminders: a task due at a time is announced a little before, once, in the app and to Windows when the app is behind other windows.</summary>
public sealed class ReminderTests
{
    private static readonly DateTime Now = new(2026, 11, 16, 13, 45, 0);

    private static (MainViewModel Main, ProjectTask Task, List<string> Notes, List<string> Windows) Open(TestApp app, bool inFront = true)
    {
        var notes = new List<string>();
        var windows = new List<string>();
        // Reminders only: the offers to undo a change made while setting up are left out.
        app.Services.ShowNote = (title, text, _) =>
        {
            if (text != "Click here to undo.")
                notes.Add(title + " | " + text);
        };
        app.Services.ShowWindowsNote = (title, text, _) => windows.Add(title + " | " + text);
        app.Services.IsInFront = () => inFront;
        var project = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Bosveld Builders new website" }).Saved!;
        var task = app.Services.Projects.AddTask(new ProjectTask
        {
            Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Send the sitemap", AssignedTo = app.Services.Me().Id,
            Due = DateOnly.FromDateTime(Now), DueTime = new TimeOnly(14, 0),
        }).Saved!;
        var main = new MainViewModel(app.Services);
        // A reminder shows as a card that stays: its title and line are what it says.
        main.ReminderCards.CollectionChanged += (_, e) =>
        {
            foreach (var card in e.NewItems?.OfType<ReminderCard>() ?? [])
                notes.Add(card.Title + " | " + card.Line);
        };
        return (main, task, notes, windows);
    }

    [Fact]
    public Task A_task_due_at_a_time_is_announced_ten_minutes_before_and_only_once() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (main, _, notes, _) = Open(app);

        Assert.Empty(main.Remind(Now));
        Assert.Single(main.Remind(Now.AddMinutes(5)));
        Assert.Empty(main.Remind(Now.AddMinutes(6)));

        Assert.Equal("Send the sitemap | Due at 14:00, in 10 minutes · Bosveld Builders new website", Assert.Single(notes).Replace("2:00 PM", "14:00", StringComparison.Ordinal));
    });

    [Fact]
    public Task Behind_other_windows_it_is_a_Windows_notification_too_and_in_front_it_is_not() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (main, _, notes, windows) = Open(app, inFront: false);
        main.Remind(Now.AddMinutes(5));
        Assert.Single(notes);
        Assert.Single(windows);

        using var other = new TestApp();
        var (front, _, frontNotes, frontWindows) = Open(other, inFront: true);
        front.Remind(Now.AddMinutes(5));
        Assert.Single(frontNotes);
        Assert.Empty(frontWindows);
    });

    [Fact]
    public Task Windows_notifications_can_be_switched_off_and_so_can_reminders() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (main, _, notes, windows) = Open(app, inFront: false);
        app.Services.Settings.Reminders = app.Services.Settings.Reminders with { Windows = false };
        main.Remind(Now.AddMinutes(5));
        Assert.Single(notes);
        Assert.Empty(windows);

        using var other = new TestApp();
        var (quiet, _, quietNotes, _) = Open(other);
        other.Services.Settings.Reminders = other.Services.Settings.Reminders with { On = false };
        Assert.Empty(quiet.Remind(Now.AddMinutes(5)));
        Assert.Empty(quietNotes);
    });

    [Fact]
    public Task A_task_given_a_time_just_now_is_picked_up_at_the_next_look() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (main, task, notes, _) = Open(app);
        Assert.Empty(main.Remind(Now));

        // Moved to five minutes from now: with ten minutes' warning, that is already due to be said.
        app.Services.Projects.ChangeTask(task.Id, t => t with { DueTime = new TimeOnly(13, 50) });

        Assert.Single(main.Remind(Now.AddMinutes(1)));
        Assert.Single(notes);
    });

    [Fact]
    public Task A_calendar_event_with_a_start_time_is_announced() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (main, task, notes, _) = Open(app);
        app.Services.Projects.ChangeTask(task.Id, t => t with { DueTime = null });
        app.Services.Store.SaveEvent(new CalendarEvent { Id = "e1", Title = "Kick-off with Amos", Date = DateOnly.FromDateTime(Now), Start = new TimeOnly(13, 50), Location = "Teams" });
        main.RemindersChanged();

        var due = Assert.Single(main.Remind(Now));

        Assert.Equal(ReminderKind.Event, due.Kind);
        Assert.StartsWith("Kick-off with Amos | Starts at ", Assert.Single(notes), StringComparison.Ordinal);
        Assert.EndsWith("in 5 minutes · Teams", notes[0], StringComparison.Ordinal);
    });

    [Fact]
    public Task Settings_has_the_choices_and_they_are_kept() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var settings = new SettingsViewModel(app.Services);
        settings.Open("reminders");
        Assert.True(settings.ShowReminders);
        Assert.Equal(10, settings.ReminderLead.Minutes);

        settings.ReminderLead = SettingsViewModel.ReminderLeads.Single(l => l.Minutes == 30);
        settings.WindowsNotes = false;

        Assert.Equal(30, app.Services.Settings.Reminders.MinutesBefore);
        Assert.False(app.Services.Settings.Reminders.Windows);
        Assert.Equal("30 minutes before", settings.ReminderLead.ToString());
    });

    [Fact]
    public Task A_reminder_card_snoozes_ticks_off_and_puts_away() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (main, task, notes, _) = Open(app);
        main.Remind(Now.AddMinutes(5));
        var card = Assert.Single(main.ReminderCards);
        Assert.True(card.CanTickOff);
        Assert.Equal(["In 5 minutes", "In 10 minutes", "In 1 hour"], card.Snoozes.Select(s => s.Label));

        // Snoozed for five minutes (by the clock it was put off at): gone now, back then, once.
        main.Snooze(card, 5, Now.AddMinutes(5));
        Assert.Empty(main.ReminderCards);
        Assert.Empty(main.Remind(Now.AddMinutes(9)));
        Assert.Single(main.Remind(Now.AddMinutes(10)));
        Assert.Empty(main.Remind(Now.AddMinutes(11)));
        Assert.Equal(2, notes.Count);

        // Done ticks the task off, with Undo.
        main.ReminderCards[0].TickOffCommand.Execute(null);
        Assert.Empty(main.ReminderCards);
        Assert.True(app.Services.Projects.GetTask(task.Id)!.Done);
    });

    [Fact]
    public Task A_task_with_no_reminder_or_its_own_lead_and_a_to_do_with_a_time() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (main, task, notes, _) = Open(app);
        app.Services.Projects.ChangeTask(task.Id, t => t with { RemindBefore = Reminders.None });
        Assert.Empty(main.Remind(Now.AddMinutes(5)));
        app.Services.Projects.ChangeTask(task.Id, t => t with { RemindBefore = 30 });
        Assert.Single(main.Remind(Now.AddMinutes(5)));

        app.Services.Store.SaveTask(new Webignite.Core.Tasks.TaskItem
        {
            Id = "todo1", Title = "Phone Amos", Due = DateOnly.FromDateTime(Now), DueTime = new TimeOnly(14, 10), Created = DateTimeOffset.UtcNow,
        });
        main.RemindersChanged();
        var due = Assert.Single(main.Remind(Now.AddMinutes(15)));
        Assert.Equal(ReminderKind.ToDo, due.Kind);
        main.ReminderCards.Single(c => c.Reminder.TargetId == "todo1").TickOffCommand.Execute(null);
        Assert.True(app.Services.Store.ListTasks().Single(t => t.Id == "todo1").Done);
        // The snoozes and what was shown are kept with the settings, over a restart.
        main.Snooze(main.ReminderCards.Single(), 60, Now.AddMinutes(15));
        Assert.Single(app.Services.Settings.Reminders.Snoozed);
    });

    [Fact]
    public Task The_drawer_and_the_new_task_panel_set_a_time_and_reminder() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var panel = new NewTaskPart(app.Services, new Webignite.Core.Tasks.TaskStart { Title = "Phone Amos", Due = DateOnly.FromDateTime(DateTime.Today) });
        Assert.True(panel.HasDue);
        panel.Time.Text = "14:";
        Assert.True(panel.Time.HasProblem);
        panel.Save();
        Assert.Null(panel.Saved);
        panel.Time.Text = "14:30";
        panel.Time.Remind = panel.Time.RemindChoices.Single(c => c.Minutes == 30);
        panel.Save();
        var todo = app.Services.Store.ListTasks().Single(t => t.Title == "Phone Amos");
        Assert.Equal((new TimeOnly(14, 30), (int?)30), (todo.DueTime, todo.RemindBefore));

        // Changed in the drawer: no reminder, a new time.
        using var drawer = new TasksDrawerPart(app.Services, () => { });
        drawer.EditToDo(todo.Id);
        var editor = drawer.Editing!;
        Assert.Equal("Usual (10 minutes before)", editor.Time.RemindChoices[0].Label);
        Assert.Equal(30, editor.Time.Remind!.Minutes);
        editor.Time.Text = "09:00";
        editor.Time.Remind = editor.Time.RemindChoices.Single(c => c.Minutes == Reminders.None);
        editor.Save();
        todo = app.Services.Store.ListTasks().Single(t => t.Id == todo.Id);
        Assert.Equal((new TimeOnly(9, 0), (int?)Reminders.None), (todo.DueTime, todo.RemindBefore));
    });
}
