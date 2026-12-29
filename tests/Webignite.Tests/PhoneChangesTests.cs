using Webignite.Core.Calendar;
using Webignite.Core.Phone;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Tests;

public class PhoneChangesTests
{
    private static readonly DateOnly Monday = new(2027, 1, 4);

    private static PhoneChange Change(PhoneChangeKind kind, string target, PhoneFields sets = PhoneFields.None) => new()
    {
        Id = PhoneChange.NewId(), At = new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.FromHours(2)), Kind = kind, Target = target, Name = "It", Sets = sets,
    };

    [Fact]
    public void A_change_only_touches_what_was_changed_on_the_phone()
    {
        var task = new ProjectTask { Id = "t", ProjectId = "p", Title = "New name on the PC", Due = Monday, DueTime = new TimeOnly(9, 0), Notes = "Long notes", Created = default!, Changed = default! };
        var moved = PhoneChanges.On(task, Change(PhoneChangeKind.TaskEdit, "t", PhoneFields.When) with { Title = "Old name", Day = Monday.AddDays(1) });
        Assert.Equal("New name on the PC", moved.Title);
        Assert.Equal(Monday.AddDays(1), moved.Due);
        Assert.Null(moved.DueTime);
        Assert.Equal("Long notes", moved.Notes);
        Assert.True(PhoneChanges.On(task, Change(PhoneChangeKind.TaskDone, "t")).Done);
    }

    [Fact]
    public void Unticking_high_leaves_a_low_task_low()
    {
        var task = new ProjectTask { Id = "t", ProjectId = "p", Title = "It", Priority = TaskPriority.Low, Created = default!, Changed = default! };
        Assert.Equal(TaskPriority.Low, PhoneChanges.On(task, Change(PhoneChangeKind.TaskEdit, "t", PhoneFields.High)).Priority);
        Assert.Equal(TaskPriority.High, PhoneChanges.On(task, Change(PhoneChangeKind.TaskEdit, "t", PhoneFields.High) with { High = true }).Priority);
        Assert.Equal(TaskPriority.Normal, PhoneChanges.On(task with { Priority = TaskPriority.High }, Change(PhoneChangeKind.TaskEdit, "t", PhoneFields.High)).Priority);
    }

    [Fact]
    public void A_note_goes_under_the_ones_there_and_only_once()
    {
        var todo = new TaskItem { Id = "t", Title = "It", Notes = "First" };
        var note = Change(PhoneChangeKind.TaskEdit, "t", PhoneFields.Note) with { Note = " Second " };
        var once = PhoneChanges.On(todo, note);
        Assert.Equal("First\nSecond", once.Notes);
        Assert.Equal("First\nSecond", PhoneChanges.On(once, note).Notes);
    }

    [Fact]
    public void A_new_entry_lasts_an_hour_unless_said_and_a_pasted_link_is_what_to_join_by()
    {
        var add = Change(PhoneChangeKind.EntryAdd, "e") with { Title = "Call", Day = Monday, Time = new TimeOnly(10, 0), Place = "https://meet.google.com/abc" };
        var entry = PhoneChanges.NewEntry(add, "eddie");
        Assert.Equal(new TimeOnly(11, 0), entry.End);
        Assert.Equal("https://meet.google.com/abc", entry.JoinLink);
        Assert.Equal("eddie", entry.Calendar);
        Assert.Null(PhoneChanges.NewEntry(add with { Time = null, End = new TimeOnly(9, 0) }, null).End);
    }

    [Fact]
    public void The_phone_shows_its_changes_before_the_pc_has_done_them()
    {
        MyWorkLine[] lines = [new() { Id = "a", Title = "A", Due = Monday }, new() { Id = "b", Title = "B" }];
        PhoneChange[] waiting =
        [
            Change(PhoneChangeKind.TaskDone, "a"),
            Change(PhoneChangeKind.TaskAdd, "c") with { Title = "C", Day = Monday },
            Change(PhoneChangeKind.TaskEdit, "c", PhoneFields.Title) with { Title = "C again" },
            Change(PhoneChangeKind.TaskEdit, "gone", PhoneFields.Title) with { Title = "Nowhere" },
        ];
        var shown = PhoneChanges.Over(lines, waiting);
        Assert.Equal(["B", "C again"], shown.Select(l => l.Title));
        Assert.True(shown[1].Todo);
        // Over a copy that already has them, nothing changes twice.
        Assert.Equal(shown, PhoneChanges.Over(shown, waiting));

        MyCalendarEntry[] entries = [new() { Id = "e", Title = "Dentist", Date = Monday, Start = new TimeOnly(9, 0), End = new TimeOnly(9, 30) }];
        var moved = Assert.Single(PhoneChanges.Over(entries, [Change(PhoneChangeKind.EntryEdit, "e", PhoneFields.When) with { Day = Monday.AddDays(2), Time = new TimeOnly(14, 0), End = new TimeOnly(14, 30) }]));
        Assert.Equal((Monday.AddDays(2), new TimeOnly(14, 0), new TimeOnly(14, 30)), (moved.Date, moved.Start!.Value, moved.End!.Value));
        Assert.Empty(PhoneChanges.Over(entries, [Change(PhoneChangeKind.EntryDelete, "e")]));
    }

    [Fact]
    public void Only_my_own_key_opens_them()
    {
        var (mine, partners) = (PersonalLock.NewKey(), PersonalLock.NewKey());
        var copy = PhoneChanges.Lock("phone", [Change(PhoneChangeKind.TaskDone, "a")], mine);
        Assert.Equal("a", Assert.Single(PhoneChanges.Open(copy, mine)!).Target);
        Assert.Null(PhoneChanges.Open(copy, partners));
        Assert.Null(PhoneChanges.Open(copy, null));
        Assert.DoesNotContain("TaskDone", copy.Locked, StringComparison.Ordinal);
    }
}
