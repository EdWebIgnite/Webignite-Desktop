using System.Text.Json;
using Webignite.Core.Calendar;
using Webignite.Core.Mail;
using Webignite.Core.Projects;
using Webignite.Core.Sync;

namespace Webignite.Services;

// My tasks, calendar and mailboxes for my phone (MyWorkCopy, MyCalendarCopy, MyMailboxesCopy): the PC sends its
// person's copies once a phone was signed in from it, the phone keeps the copies it takes, and a PC never takes one in,
// so neither PC shows the other person's own projects. All three are locked again with the personal
// key, so the other PC and the server can't even read them.
public sealed partial class SyncService
{
    /// <summary>On a PC: set once a phone was signed in from it, so its person's tasks go to the server for the phone.</summary>
    public const string MyWorkToPhoneName = "my-work-to-phone";

    /// <summary>On the phone: the copies taken in, by whose they are.</summary>
    public const string MyWorkName = "my-work";

    /// <summary>On the phone: the calendars taken in, by whose they are, still locked with the personal key.</summary>
    public const string MyCalendarName = "my-calendar";

    /// <summary>On the phone: the mailboxes taken in, by whose they are, still locked with the personal key.</summary>
    public const string MyMailboxesName = "my-mailboxes";

    /// <summary>
    /// On a PC: a mailbox's saved password, so its mailboxes go to the phone with them. Unset on the phone, which
    /// sends nothing, and in tests that don't send mailboxes.
    /// </summary>
    public Func<MailAccount, string?>? MailPassword { get; init; }

    /// <summary>From now on this PC sends its person's tasks with each full sync, for the phone signed in from it.</summary>
    public void SendMyWorkToPhone() => store.SetSetting(MyWorkToPhoneName, true);

    public bool SendsMyWork => store.GetSetting<bool>(MyWorkToPhoneName);

    /// <summary>This person's tasks as their PC last sent them, still locked when it locks them, on the phone; null before any came.</summary>
    public MyWorkCopy? MyWorkOf(string personId) =>
        store.GetSetting<Dictionary<string, MyWorkCopy>>(MyWorkName)?.GetValueOrDefault(personId);

    /// <summary>This person's calendar as their PC last sent it, still locked, on the phone; null before any came.</summary>
    public MyCalendarCopy? MyCalendarOf(string personId) =>
        store.GetSetting<Dictionary<string, MyCalendarCopy>>(MyCalendarName)?.GetValueOrDefault(personId);

    /// <summary>This person's mailboxes as their PC last sent them, still locked, on the phone; null before any came.</summary>
    public MyMailboxesCopy? MyMailboxesOf(string personId) =>
        store.GetSetting<Dictionary<string, MyMailboxesCopy>>(MyMailboxesName)?.GetValueOrDefault(personId);

    private IEnumerable<Out> OutgoingMyWork()
    {
        if (!SendsMyWork || store.GetSetting<TeamSettings>(TeamName) is not { Me: { } me } team)
            yield break;
        // Tasks lock with the personal key once there is one; a phone signed in before there were such keys still gets
        // them under the workspace key alone. The calendar goes only with the personal key, made when the phone's
        // code was shown.
        var work = MyWorkCopies.Make(me.Id, store.ListProjectTasks(), store.ListProjects(), store.ListTasks(), team.NameOf);
        yield return Make(SyncKinds.MyWork, me.Id, account.PersonalKey is { } lockKey ? MyWorkCopies.Lock(work, lockKey) : work);
        if (account.PersonalKey is not { } personal)
            yield break;
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var events = store.ListEvents(today.AddDays(-MyCalendarCopies.DaysBack), today.AddDays(MyCalendarCopies.DaysAhead));
        yield return Make(SyncKinds.MyCalendar, me.Id, MyCalendarCopies.Make(me.Id, events, today, personal));
        if (MailPassword is { } password)
            yield return Make(SyncKinds.MyMailboxes, me.Id, MyMailboxes.Make(me.Id, store.ListMailAccounts().Select(a => (a, password(a))), personal));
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

    private Taken TakeInMyMailboxes(string id, string json)
    {
        if (OnlyTakes is null)
            return Taken.Same;
        if (JsonSerializer.Deserialize<MyMailboxesCopy>(json, RecordLock.Json) is not { } copy || copy.Of != id)
            return Taken.Unreadable;
        var all = store.GetSetting<Dictionary<string, MyMailboxesCopy>>(MyMailboxesName) ?? new Dictionary<string, MyMailboxesCopy>(StringComparer.Ordinal);
        all[id] = copy;
        store.SetSetting(MyMailboxesName, all);
        return Taken.Changed;
    }
}
