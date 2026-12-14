using Webignite.Core;
using Webignite.Core.Calendar;

namespace Webignite.Desktop;

/// <summary>
/// Something dragged to another day in the Calendar, or to a time in the week's hours: a meeting moves there keeping
/// its length, a task gets that day (and that time, for one in a project). Quote and invoice dates aren't moved this
/// way. Each move can be undone. Returns why not, or null.
/// </summary>
public static class AgendaMoves
{
    public static string? Move(AppServices services, AgendaItem item, DateOnly day, TimeOnly? at, Action refresh)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        switch (item.Kind)
        {
            case AgendaKind.Event when services.Store.ListEvents(item.Date, item.Date).FirstOrDefault(e => e.Id == item.SourceId) is { } was:
            {
                // Moved only here, it would jump back at the next read from Google, and the guests would never hear of it.
                if (was.GoogleId is not null)
                    return InGoogle(was, "moved");
                var (start, end) = at is { } to ? DayHours.Moved(was.Start, was.End, to) : (was.Start ?? default, was.End);
                var moved = was with { Date = day, Start = at is null ? was.Start : start, End = at is null ? was.End : end };
                services.Store.SaveEvent(moved);
                services.TodayChanged();
                services.OfferUndo($"Moved {was.Title} to {Wording.Day(day, today)}", () =>
                {
                    // Only the move is undone: whatever changed on it since (its title, notes, people) stays.
                    if (services.Store.GetEvent(was.Id) is not { } now)
                        return;
                    services.Store.SaveEvent(now with { Date = was.Date, Start = was.Start, End = was.End });
                    services.TodayChanged();
                    refresh();
                });
                break;
            }
            case AgendaKind.Task when services.Store.ListTasks().FirstOrDefault(t => t.Id == item.SourceId) is { } todo:
                services.Store.ChangeTask(todo.Id, t => t with { Due = day });
                services.TodayChanged();
                services.OfferUndo($"{todo.Title} is due {Wording.Day(day, today)}", () =>
                {
                    services.Store.ChangeTask(todo.Id, t => t with { Due = todo.Due });
                    services.TodayChanged();
                    refresh();
                });
                break;
            case AgendaKind.ProjectTask:
                // Undo is offered by the change itself.
                var (_, problems) = services.Projects.ChangeTask(item.SourceId, t => t with { Due = day, DueTime = at ?? t.DueTime });
                return problems.Count > 0 ? $"{item.Title}: {string.Join(" ", problems)}" : null;
            default:
                return "Quote and invoice dates are changed on the quote or invoice itself.";
        }
        return null;
    }

    /// <summary>Why a meeting read from Google Calendar isn't moved or deleted from the calendar here.</summary>
    public static string InGoogle(CalendarEvent meeting, string done) =>
        $"{meeting.Title} is in Google Calendar, so it is {done} there. It follows here at the next read from Google.";
}
