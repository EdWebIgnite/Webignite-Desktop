using System.Globalization;
using Webignite.Core.Projects;

namespace Webignite.Tests;

public sealed class MatrixTests
{
    private static readonly DateOnly Today = new(2026, 11, 25);
    private static readonly ProjectTask Task = new() { Id = "t", ProjectId = "p", Title = "Book the train" };

    [Fact]
    public void Important_is_high_priority_and_urgent_is_marked_or_due_within_two_days()
    {
        Assert.Equal(MatrixBox.Later, Matrix.BoxOf(Task, Today));
        Assert.Equal(MatrixBox.Plan, Matrix.BoxOf(Task with { Priority = TaskPriority.High, Due = Today.AddDays(5) }, Today));
        Assert.Equal(MatrixBox.DoNow, Matrix.BoxOf(Task with { Priority = TaskPriority.High, Due = Today.AddDays(2) }, Today));
        Assert.Equal(MatrixBox.QuickOrHandOver, Matrix.BoxOf(Task with { Urgent = true }, Today));
        Assert.Equal(MatrixBox.QuickOrHandOver, Matrix.BoxOf(Task with { Due = Today.AddDays(-3) }, Today));
    }

    [Fact]
    public void Dragging_to_a_box_makes_it_belong_there()
    {
        foreach (var box in Matrix.Boxes)
            foreach (var start in new[] { Task, Task with { Priority = TaskPriority.High, Due = Today }, Task with { Urgent = true, Priority = TaskPriority.Low } })
                Assert.Equal(box, Matrix.BoxOf(Matrix.MoveTo(start, box, Today), Today));
    }

    [Fact]
    public void A_task_due_soon_dragged_out_of_urgent_moves_to_next_week_and_low_priority_stays_low()
    {
        var moved = Matrix.MoveTo(Task with { Due = Today.AddDays(1), Priority = TaskPriority.Low }, MatrixBox.Later, Today);

        Assert.Equal(Today.AddDays(7), moved.Due);
        Assert.Equal(TaskPriority.Low, moved.Priority);
    }

    [Fact]
    public void Waiting_three_days_is_due_a_nudge_with_a_short_chase()
    {
        var waiting = Task with { Title = "Signed contract", WaitingFor = "Hannah Lowe", WaitingSince = Today.AddDays(-4) };

        Assert.True(Waiting.DueANudge(waiting, Today));
        Assert.False(Waiting.DueANudge(waiting with { WaitingSince = Today.AddDays(-1) }, Today));
        Assert.False(Waiting.DueANudge(waiting with { Done = true }, Today));
        Assert.Equal("Waiting on Hannah Lowe for 4 days", Waiting.Line(waiting, Today));
        var (subject, body) = Waiting.Chase(waiting, "Jo", Today, CultureInfo.InvariantCulture);
        Assert.Equal("Following up: Signed contract", subject);
        Assert.StartsWith("Hi Hannah,", body, StringComparison.Ordinal);
        Assert.Contains("Saturday 21 November", body, StringComparison.Ordinal);
        Assert.EndsWith("Jo", body, StringComparison.Ordinal);
    }
}
