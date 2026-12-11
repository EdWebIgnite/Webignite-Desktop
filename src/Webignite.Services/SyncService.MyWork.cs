using System.Text.Json;
using Webignite.Core.Calendar;
using Webignite.Core.Projects;
using Webignite.Core.Sync;

namespace Webignite.Services;

// My tasks and my calendar for my phone (MyWorkCopy, MyCalendarCopy): the PC sends its person's copies once a phone
// was signed in from it, the phone keeps the copies it takes, and a PC never takes one in, so neither PC shows the
// other person's own projects. The calendar is locked again with the personal key, so the other PC can't even read it.
public sealed partial class SyncService
{
    /// <summary>On a PC: set once a phone was signed in from it, so its person's tasks go to the server for the phone.</summary>
    public const string MyWorkToPhoneName = "my-work-to-phone";

    /// <summary>On the phone: the copies taken in, by whose they are.</summary>
    public const string MyWorkName = "my-work";

    /// <summary>On the phone: the calendars taken in, by whose they are, still locked with the personal key.</summary>
    public const string MyCalendarName = "my-calendar";

    /// <summary>From now on this PC sends its person's tasks with each full sync, for the phone signed in from it.</summary>
    public void SendMyWorkToPhone() => store.SetSetting(MyWorkToPhoneName, true);

    public bool SendsMyWork => store.GetSetting<bool>(MyWorkToPhoneName);

    /// <summary>This person's tasks as their PC last sent them, on the phone; null before any came.</summary>
    public MyWorkCopy? MyWorkOf(string personId) =>
        store.GetSetting<Dictionary<string, MyWorkCopy>>(MyWorkName)?.GetValueOrDefault(personId);

    /// <summary>This person's calendar as their PC last sent it, still locked, on the phone; null before any came.</summary>
    public MyCalendarCopy? MyCalendarOf(string personId) =>
        store.GetSetting<Dictionary<string, MyCalendarCopy>>(MyCalendarName)?.GetValueOrDefault(personId);

    private IEnumerable<Out> OutgoingMyWork()
    {
        if (!SendsMyWork || store.GetSetting<TeamSettings>(TeamName) is not { Me: { } me } team)
            yield break;
        yield return Make(SyncKinds.MyWork, me.Id, MyWorkCopies.Make(me.Id, store.ListProjectTasks(), store.ListProjects(), store.ListTasks(), team.NameOf));
        // The calendar only with the personal key, made when the phone's code was shown.
        if (account.PersonalKey is not { } personal)
            yield break;
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var events = store.ListEvents(today.AddDays(-MyCalendarCopies.DaysBack), today.AddDays(MyCalendarCopies.DaysAhead));
        yield return Make(SyncKinds.MyCalendar, me.Id, MyCalendarCopies.Make(me.Id, events, today, personal));
    }

    private Taken TakeInMyWork(string id, string json)
    {
        // A PC doesn't show anyone's copy: your own tasks are on it already, and your partner's are theirs.
        if (OnlyTakes is null)
            return Taken.Same;
        if (JsonSerializer.Deserialize<MyWorkCopy>(json, RecordLock.Json) is not { } copy || copy.Of != id)
            return Taken.Unreadable;
        var all = store.GetSetting<Dictionary<string, MyWorkCopy>>(MyWorkName) ?? new Dictionary<string, MyWorkCopy>(StringComparer.Ordinal);
        all[id] = copy;
        store.SetSetting(MyWorkName, all);
        return Taken.Changed;
    }

    private Taken TakeInMyCalendar(string id, string json)
    {
        if (OnlyTakes is null)
            return Taken.Same;
        if (JsonSerializer.Deserialize<MyCalendarCopy>(json, RecordLock.Json) is not { } copy || copy.Of != id)
            return Taken.Unreadable;
        var all = store.GetSetting<Dictionary<string, MyCalendarCopy>>(MyCalendarName) ?? new Dictionary<string, MyCalendarCopy>(StringComparer.Ordinal);
        all[id] = copy;
        store.SetSetting(MyCalendarName, all);
        return Taken.Changed;
    }
}
