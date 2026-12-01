using Webignite.Core.Projects;

namespace Webignite.Tests;

public sealed class TaskUndoTests
{
    private static readonly DateOnly Today = new(2026, 11, 25);
    private static readonly ProjectTask Train = new() { Id = "t1", ProjectId = "p1", Title = "Book the train", Due = Today };

    [Fact]
    public void Ticking_dating_and_giving_are_worth_undo_but_typing_is_not()
    {
        Assert.True(TaskUndo.Worth(Train, Train with { Done = true }));
        Assert.True(TaskUndo.Worth(Train, Train with { Due = Today.AddDays(2) }));
        Assert.True(TaskUndo.Worth(Train, Train with { AssignedTo = "sam" }));
        Assert.False(TaskUndo.Worth(Train, Train with { Title = "Book the trains", Notes = "First class" }));
        Assert.False(TaskUndo.Worth(Train, Train with { Order = 5 }));
    }

    [Fact]
    public void The_offer_says_what_happened()
    {
        Assert.Equal("Ticked off Book the train", TaskUndo.Describe(Train, Train with { Done = true }, Today));
        Assert.Equal("Book the train is due tomorrow", TaskUndo.Describe(Train, Train with { Due = Today.AddDays(1) }, Today));
        Assert.Equal("Book the train is given to Sam", TaskUndo.Describe(Train, Train with { AssignedTo = "sam" }, Today, _ => "Sam"));
        Assert.Equal("Book the train is high priority", TaskUndo.Describe(Train, Train with { Priority = TaskPriority.High }, Today));
        Assert.Equal("Changed Book the train", TaskUndo.Describe(Train, Train with { Due = null, Priority = TaskPriority.High }, Today));
    }

    [Fact]
    public void Putting_back_undoes_only_that_change_and_keeps_what_came_after()
    {
        var moved = Train with { Due = Today.AddDays(3) };
        var thenTicked = moved with { Done = true, Title = "Book the train to London" };

        var back = TaskUndo.PutBack(thenTicked, Train, moved);

        Assert.Equal(Today, back.Due);
        Assert.True(back.Done);
        Assert.Equal("Book the train to London", back.Title);
    }

    [Fact]
    public void A_field_changed_again_since_is_left_as_it_is_now()
    {
        var moved = Train with { Due = Today.AddDays(3) };
        var movedAgain = moved with { Due = Today.AddDays(7) };

        Assert.Equal(Today.AddDays(7), TaskUndo.PutBack(movedAgain, Train, moved).Due);
    }

    [Fact]
    public void Who_it_is_for_and_the_company_can_be_undone()
    {
        Assert.True(TaskUndo.Worth(Train, Train with { For = "sam" }));
        Assert.Equal("Book the train is for Sam", TaskUndo.Describe(Train, Train with { For = "sam" }, Today, _ => "Sam"));
        var waiting = Train with { WaitingFor = "Sam", WaitingSince = Today };
        Assert.Equal("Got it: Book the train isn't waiting any more", TaskUndo.Describe(waiting, Train, Today));
        Assert.Equal("Book the train is waiting on Sam", TaskUndo.Describe(Train, waiting, Today));
        Assert.Null(TaskUndo.PutBack(Train with { CompanyId = "homes" }, Train, Train with { CompanyId = "homes" }).CompanyId);
    }
}
