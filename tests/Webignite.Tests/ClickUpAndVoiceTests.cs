using System.Text.Json.Nodes;
using Webignite.Core.Projects;

namespace Webignite.Tests;

/// <summary>Step 13: ClickUp both ways, and voice notes split into tasks.</summary>
public sealed class ClickUpAndVoiceTests
{
    [Fact]
    public void A_voice_note_becomes_one_task_per_thing_asked()
    {
        var tasks = VoiceNotes.Split("Hi, it's Sam. Can you book my train to London for Thursday, and remind Alex about the school forms tomorrow. "
            + "Also chase Leah for the signed lease. Thanks!");
        Assert.Equal(["Book my train to London for Thursday", "Remind Alex about the school forms tomorrow", "Chase Leah for the signed lease"], tasks);
    }

    [Fact]
    public void Fillers_and_sign_offs_are_left_out()
    {
        Assert.Equal(["Order more printer ink"], VoiceNotes.Split("Um, okay, so. Order more printer ink. That's all, bye."));
    }

    private static readonly JsonNode Task = JsonNode.Parse("""
        {"id":"86abc","name":"Send the site survey","text_content":"For 14 Hollins Road","status":{"status":"to do","type":"open"},
         "due_date":"1764460800000","url":"https://app.clickup.com/t/86abc","priority":{"id":"2","priority":"high"}}
        """)!;

    [Fact]
    public void A_clickup_task_is_read_with_its_due_date_and_priority()
    {
        var t = ClickUp.Read(Task)!;
        Assert.Equal(("86abc", "Send the site survey", "For 14 Hollins Road", false, 2), (t.Id, t.Name, t.Description, t.Closed, t.Priority));
        Assert.NotNull(t.Due);
    }

    [Fact]
    public void Reading_adds_new_tasks_updates_known_ones_and_keeps_what_was_set_here()
    {
        var known = new ProjectTask { Id = "p1", ProjectId = "cu", Title = "Old name", ClickUpId = "86abc", For = "alex" };
        var fresh = new ClickUpTask("86new", "Order skip", null, null, false, "https://app.clickup.com/t/86new", 4);
        var closed = new ClickUpTask("86old", "Done long ago", null, null, true, "", null);

        var changed = ClickUp.Merge([known], [ClickUp.Read(Task)!, fresh, closed], "cu", () => "p2");

        Assert.Equal(2, changed.Count);
        Assert.Equal(("Send the site survey", "alex"), (changed[0].Title, changed[0].For));
        Assert.Equal(("p2", "86new", TaskPriority.Low), (changed[1].Id, changed[1].ClickUpId, changed[1].Priority));
    }

    [Fact]
    public void A_task_sent_to_clickup_takes_its_name_notes_due_date_and_priority()
    {
        var body = ClickUp.NewTask(new ProjectTask { Id = "t", ProjectId = "p", Title = "Book the venue", Notes = "For 40", Due = new DateOnly(2026, 12, 4), Priority = TaskPriority.High }, 42);
        Assert.Equal(("Book the venue", "For 40", 2), ((string?)body["name"], (string?)body["description"], (int)body["priority"]!));
        Assert.Equal(42L, (long)body["assignees"]![0]!);
        Assert.NotNull(body["due_date"]);
    }
}
