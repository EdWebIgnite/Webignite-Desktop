using Webignite.Core;
using Webignite.Core.Calendar;

namespace Webignite.Desktop;

/// <summary>
/// Something dragged to another day in the Calendar, or to a time in the week's hours: a meeting moves there keeping
/// its length, a task gets that day and that time. Quote and invoice dates aren't moved this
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
                // One over several days moves whole, whichever day of it was dragged.
                if (was.Span is not null)
                {
                    var back = Replace(services, was, EventDays.Changed(moved));
                    services.TodayChanged();
                    services.OfferUndo($"Moved {was.Title}", () =>
                    {
                        back();
                        services.TodayChanged();
                        refresh();
                    });
                    break;
                }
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
                services.Store.ChangeTask(todo.Id, t => t with { Due = day, DueTime = at ?? t.DueTime });
                services.TodayChanged();
                services.OfferUndo($"{todo.Title} is due {Wording.DayPut(day, today)}", () =>
                {
                    services.Store.ChangeTask(todo.Id, t => t with { Due = todo.Due, DueTime = todo.DueTime });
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

    /// <summary>Every part of an entry kept on this PC: one, or one a day for an entry over several days.</summary>
    public static IReadOnlyList<CalendarEvent> Parts(AppServices services, CalendarEvent entry) => entry is { Span: { } span, GoogleId: null }
        ? [.. services.Store.ListEvents(DateOnly.FromDateTime(span.From), DateOnly.FromDateTime(span.To)).Where(e => EventDays.Whole(e.Id) == EventDays.Whole(entry.Id))]
        : [entry];

    /// <summary>Puts these in place of an entry, all its days included. Returns what puts it back as it was.</summary>
    public static Action Replace(AppServices services, CalendarEvent entry, IReadOnlyList<CalendarEvent> with)
    {
        var parts = Parts(services, entry);
        void Swap(IReadOnlyList<CalendarEvent> going, IReadOnlyList<CalendarEvent> coming)
        {
            foreach (var e in going)
                services.Store.DeleteEvent(e.Id);
            foreach (var e in coming)
                services.Store.SaveEvent(e);
        }
        Swap(parts, with);
        return () => Swap(with, parts);
    }

    /// <summary>
    /// Takes an entry out of the calendar, all its days with it, with Undo. One in Google is only deleted there: nothing goes,
    /// and why is said. Returns whether it went.
    /// </summary>
    public static bool Delete(AppServices services, string id, string undoText, Action refresh)
    {
        if (services.Store.GetEvent(id) is not { } gone)
            return false;
        // Deleted only here, a meeting read from Google would be back at the next read.
        if (gone.GoogleId is not null)
        {
            services.ShowNote?.Invoke("Not deleted", InGoogle(gone, "deleted"), null);
            return false;
        }
        var back = Replace(services, gone, []);
        refresh();
        services.OfferUndo(undoText, () =>
        {
            back();
            refresh();
        });
        return true;
    }

    /// <summary>Why a meeting read from Google Calendar isn't moved or deleted from the calendar here.</summary>
    public static string InGoogle(CalendarEvent meeting, string done) =>
        $"{meeting.Title} is in Google Calendar, so it is {done} there. It follows here at the next read from Google.";
}
