using System.Net;
using System.Text;
using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Step 13: ClickUp both ways against a stand-in for ClickUp, and a voice note made into tasks.</summary>
public sealed class ClickUpVoiceTests
{
    // Answers as ClickUp would: one task assigned to the person, and a new task made in a list.
    private sealed class FakeClickUp : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            Asked.Add(request.Method + " " + path);
            var json = path switch
            {
                _ when path.Contains("/team/9/task", StringComparison.Ordinal) =>
                    """{"tasks":[{"id":"86a","name":"Send the site survey","status":{"type":"open"},"url":"https://app.clickup.com/t/86a"}],"last_page":true}""",
                _ when path.Contains("/list/77/task", StringComparison.Ordinal) =>
                    """{"id":"86new","name":"Book the venue","status":{"type":"open"},"url":"https://app.clickup.com/t/86new"}""",
                _ => "{}",
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    private static (TestApp App, FakeClickUp ClickUp) Connected()
    {
        var clickUp = new FakeClickUp();
        var app = new TestApp(clickUp);
        app.Services.Secrets.Write(ClickUpSync.TokenName, "pk_test");
        app.Services.Settings.ClickUp = new ClickUpSettings { TeamId = "9", UserId = 42, ListId = "77", ListName = "Ops / Tasks" };
        return (app, clickUp);
    }

    [Fact]
    public async Task Tasks_assigned_in_clickup_come_into_the_planner_once()
    {
        var (app, _) = Connected();
        using (app)
        {
            Assert.Null(await app.Services.ClickUp.ReadAsync(CancellationToken.None));
            Assert.Null(await app.Services.ClickUp.ReadAsync(CancellationToken.None));

            var project = Assert.Single(app.Services.Projects.Projects(), p => p.Name == ClickUp.ProjectName);
            var task = Assert.Single(app.Services.Projects.AllTasks(project.Id));
            Assert.Equal(("Send the site survey", "86a"), (task.Title, task.ClickUpId));
        }
    }

    [Fact]
    public async Task A_task_goes_to_clickup_only_when_sent_and_is_linked()
    {
        var (app, clickUp) = Connected();
        using (app)
        {
            var project = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Events" }).Saved!;
            var task = app.Services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Book the venue" }).Saved!;
            Assert.DoesNotContain(clickUp.Asked, a => a.StartsWith("POST", StringComparison.Ordinal));

            Assert.Null(await app.Services.ClickUp.SendAsync(task));

            Assert.Contains(clickUp.Asked, a => a.StartsWith("POST /api/v2/list/77/task", StringComparison.Ordinal));
            Assert.Equal("86new", app.Services.Projects.GetTask(task.Id)!.ClickUpId);
            Assert.Equal("It is in ClickUp already.", await app.Services.ClickUp.SendAsync(app.Services.Projects.GetTask(task.Id)!));
        }
    }

    [Fact]
    public Task A_voice_note_becomes_tasks_once_the_ticked_ones_are_added() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var closed = false;
        var voice = new VoiceNotePart(app.Services, () => closed = true)
        {
            Words = "Can you order more printer ink. Also call the school about Friday.",
        };
        voice.MakeTasksCommand.Execute(null);
        Assert.Equal(["Order more printer ink", "Call the school about Friday"], voice.Rows.Select(r => r.Text));

        voice.Rows[1].Keep = false;
        await voice.AddCommand.ExecuteAsync(null);

        Assert.Contains(app.Store.ListTasks(), t => t.Title == "Order more printer ink");
        Assert.DoesNotContain(app.Store.ListTasks(), t => t.Title.StartsWith("Call the school", StringComparison.Ordinal));
        Assert.False(closed); // the one left unticked is still there to decide on
    });
}
