using Webignite.Core;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Desktop;

/// <summary>
/// What the right-click menu on a project task offers, wherever the task shows (a project's list and board, My day,
/// the matrix, the calendar): when it is due, a diary entry for it, ClickUp, its client and the person it waits on,
/// a chase while it waits, and moving it to another project or to My tasks (<see cref="TaskMoving"/>). A change goes through <c>services.Projects</c>, which offers Undo and tells the pages.
/// </summary>
public static class TaskMenus
{
    public static IReadOnlyList<MenuLine> For(AppServices services, ProjectTask task)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var lines = new List<MenuLine>
        {
            new("Due")
            {
                Items =
                [
                    new("Today", () => Due(services, task, today)),
                    new("Tomorrow", () => Due(services, task, today.AddDays(1))),
                    new("Next week", () => Due(services, task, TaskGroups.NextMonday(today))),
                    new("No date", () => Due(services, task, null)),
                ],
            },
            new("Put in the diary", () => PutInDiary(services, task)) { Tip = "An entry on the day it's due, or today. A note lets you take it out again." },
        };
        if (CanSendToClickUp(services, task))
            lines.Add(new("Send to ClickUp", () => SendToClickUp(services, task).Forget("Sending a task to ClickUp", tell: true)));
        if (ClientOf(services, task) is { } client)
            lines.Add(new($"Open {client.Name}", () => services.Go.Client(client)));
        if (ContactRules.Named(services.Contacts.List(), task.WaitingFor) is { } person)
            lines.Add(new($"Open {person.Name} in Contacts", () => services.Go.Person(person.Id)));
        if (Waiting.IsWaiting(task))
            lines.Add(new("Draft a chase", () => Chase(services, task)) { Tip = $"A short mail asking {task.WaitingFor?.Trim()} about it, opened in Mail for you to send" });
        if (task.ParentId is null)
            lines.Add(TaskMoving.MenuFor(services, task));
        return lines;
    }

    private static void Due(AppServices services, ProjectTask task, DateOnly? day)
    {
        var (_, problems) = services.Projects.ChangeTask(task.Id, t => t with { Due = day, DueTime = day is null ? null : t.DueTime });
        if (problems.Count > 0)
            services.ShowNote?.Invoke("It can't have that date", string.Join(" ", problems), null);
    }

    /// <summary>The client a task is for: its own, or its project's.</summary>
    public static Webignite.Core.Clients.Client? ClientOf(AppServices services, ProjectTask task) =>
        (task.ClientId ?? services.Projects.Get(task.ProjectId)?.ClientId) is { } id ? services.Clients.Get(id) : null;

    /// <summary>A diary entry for the task on its due day (today when it has none or is late), with Undo.</summary>
    public static void PutInDiary(AppServices services, ProjectTask task)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var made = services.Store.SaveEvent(CalendarEvents.ForTask(task.Title, task.Due, task.DueTime, today, ClientOf(services, task)?.Name));
        services.AreasChanged?.Invoke(["calendar"]);
        services.OfferUndo($"Put {made.Title} in the diary for {Wording.Day(made.Date, today)}", () =>
        {
            services.Store.DeleteEvent(made.Id);
            services.AreasChanged?.Invoke(["calendar"]);
        });
    }

    /// <summary>Send to ClickUp, as on the task panel: once ClickUp is set up and the task isn't there yet.</summary>
    public static bool CanSendToClickUp(AppServices services, ProjectTask task) =>
        services.Settings.PaTools && task.ClickUpId is null && task.ClickUpUrl is not { Length: > 0 } && services.Settings.ClickUp.ListId is not null && services.ClickUp.Client is not null;

    private static async Task SendToClickUp(AppServices services, ProjectTask task)
    {
        var problem = await services.ClickUp.SendAsync(task);
        services.ShowNote?.Invoke(problem is null ? "In ClickUp" : "Couldn't send it to ClickUp",
            problem ?? $"{task.Title} is in {services.Settings.ClickUp.ListName}.", null);
    }

    /// <summary>Opens a short chase to the person waited on, by name from Contacts when there; nothing is sent until Send.</summary>
    public static void Chase(AppServices services, ProjectTask task)
    {
        var (subject, body) = Waiting.Chase(task, services.Me().Name, DateOnly.FromDateTime(DateTime.Today), System.Globalization.CultureInfo.InvariantCulture); // the mail is in English, whatever the PC
        if (services.Drafts.EverydayMailbox is not { } from)
        {
            services.ShowNote?.Invoke("No mailbox yet", MailDrafts.NoMailbox, null);
            return;
        }
        var to = ContactRules.Named(services.Contacts.List(), task.WaitingFor)?.Emails.FirstOrDefault()?.Value;
        services.Drafts.Open(new MailDraft(from, to, subject, body));
    }
}
