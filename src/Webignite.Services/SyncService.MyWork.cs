using System.Text.Json;
using Webignite.Core.Calendar;
using Webignite.Core.Mail;
using Webignite.Core.Phone;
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
        Mine(store.GetSetting<Dictionary<string, MyWorkCopy>>(MyWorkName), personId);

    /// <summary>This person's calendar as their PC last sent it, still locked, on the phone; null before any came.</summary>
    public MyCalendarCopy? MyCalendarOf(string personId) =>
        Mine(store.GetSetting<Dictionary<string, MyCalendarCopy>>(MyCalendarName), personId);

    /// <summary>This person's mailboxes as their PC last sent them, still locked, on the phone; null before any came.</summary>
    public MyMailboxesCopy? MyMailboxesOf(string personId) =>
        Mine(store.GetSetting<Dictionary<string, MyMailboxesCopy>>(MyMailboxesName), personId);

    // The one my own PC keeps apart from my other PC's, once there is one.
    private T? Mine<T>(Dictionary<string, T>? all, string personId) where T : class =>
        account.PersonalKey is { } key && all?.GetValueOrDefault(PersonalLock.ApartId(personId, key)) is { } apart ? apart : all?.GetValueOrDefault(personId);

    /// <summary>On a PC: set once my other PC was seen to send copies for a phone too, so this one's go under an id of their own.</summary>
    private const string TwoPcsName = "my-work-two-pcs";

    // The ids this PC's copies go under: mine, which a phone from before two PCs were told apart reads, and with two PCs
    // one of this PC's own as well.
    private IEnumerable<string> CopyIds(string me)
    {
        yield return me;
        if (account.PersonalKey is { } key && store.GetSetting<bool>(TwoPcsName))
            yield return PersonalLock.ApartId(me, key);
    }

    // On a PC. A copy of my own tasks that this PC's key doesn't open is from my other PC.
    private void NoteOtherPc(string id, string json)
    {
        if (store.GetSetting<bool>(TwoPcsName) || store.GetSetting<TeamSettings>(TeamName)?.Me?.Id != id
            || JsonSerializer.Deserialize<MyWorkCopy>(json, RecordLock.Json) is not { Locked: { } locked } || PersonalLock.Open(locked, account.PersonalKey) is not null)
            return;
        store.SetSetting(TwoPcsName, true);
    }

    private IEnumerable<Out> OutgoingMyWork()
    {
        if (!SendsMyWork || store.GetSetting<TeamSettings>(TeamName) is not { Me: { } me } team)
            yield break;
        // Tasks lock with the personal key once there is one; a phone signed in before there were such keys still gets
        // them under the workspace key alone. The calendar goes only with the personal key, made when the phone's
        // code was shown.
        var work = MyWorkCopies.Make(me.Id, store.ListProjectTasks(), store.ListProjects(), store.ListTasks(), team.NameOf);
        foreach (var id in CopyIds(me.Id))
            yield return Make(SyncKinds.MyWork, id, account.PersonalKey is { } lockKey ? MyWorkCopies.Lock(work with { Of = id }, lockKey) : work);
        if (account.PersonalKey is not { } personal)
            yield break;
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var events = store.ListEvents(today.AddDays(-MyCalendarCopies.DaysBack), today.AddDays(MyCalendarCopies.DaysAhead));
        foreach (var id in CopyIds(me.Id))
            yield return Make(SyncKinds.MyCalendar, id, MyCalendarCopies.Make(id, events, today, personal));
        if (MailPassword is not { } password)
            yield break;
        var mailboxes = store.ListMailAccounts().Select(a => (a, password(a))).ToList();
        foreach (var id in CopyIds(me.Id))
            yield return Make(SyncKinds.MyMailboxes, id, MyMailboxes.Make(id, mailboxes, personal));
    }

    /// <summary>
    /// On the phone. Someone with two PCs has a personal key on each, and both send their copy under that one person's
    /// id; the phone holds the key of the PC it was signed in from. A copy it can't open never takes the place of one
    /// it can, or its tasks, calendar and mailboxes would go unreadable each time the other PC synced. A phone with no
    /// key at all (signed in before there were such keys) takes what comes, so it still says to sign in again.
    /// </summary>
    private bool KeepsTheOneItOpens(Func<byte[], bool> haveOpens, Func<byte[], bool> arrivingOpens) =>
        account.PersonalKey is { } key && haveOpens(key) && !arrivingOpens(key);

    private Taken TakeInMyWork(string id, string json)
    {
        // A PC doesn't show anyone's copy: your own tasks are on it already, and your partner's are theirs.
        if (OnlyTakes is null)
        {
            NoteOtherPc(id, json);
            return Taken.Same;
        }
        if (PersonalLock.IsForAnother(id, account.PersonalKey))
            return Taken.Same;
        if (JsonSerializer.Deserialize<MyWorkCopy>(json, RecordLock.Json) is not { } copy || copy.Of != id)
            return Taken.Unreadable;
        var all = store.GetSetting<Dictionary<string, MyWorkCopy>>(MyWorkName) ?? new Dictionary<string, MyWorkCopy>(StringComparer.Ordinal);
        if (all.TryGetValue(id, out var have) && KeepsTheOneItOpens(key => MyWorkCopies.Open(have, key) is not null, key => MyWorkCopies.Open(copy, key) is not null))
            return Taken.Same;
        all[id] = copy;
        store.SetSetting(MyWorkName, all);
        return Taken.Changed;
    }

    private Taken TakeInMyCalendar(string id, string json)
    {
        if (OnlyTakes is null || PersonalLock.IsForAnother(id, account.PersonalKey))
            return Taken.Same;
        if (JsonSerializer.Deserialize<MyCalendarCopy>(json, RecordLock.Json) is not { } copy || copy.Of != id)
            return Taken.Unreadable;
        var all = store.GetSetting<Dictionary<string, MyCalendarCopy>>(MyCalendarName) ?? new Dictionary<string, MyCalendarCopy>(StringComparer.Ordinal);
        if (all.TryGetValue(id, out var have) && KeepsTheOneItOpens(key => MyCalendarCopies.Open(have, key) is not null, key => MyCalendarCopies.Open(copy, key) is not null))
            return Taken.Same;
        all[id] = copy;
        store.SetSetting(MyCalendarName, all);
        return Taken.Changed;
    }

    private Taken TakeInMyMailboxes(string id, string json)
    {
        if (OnlyTakes is null || PersonalLock.IsForAnother(id, account.PersonalKey))
            return Taken.Same;
        if (JsonSerializer.Deserialize<MyMailboxesCopy>(json, RecordLock.Json) is not { } copy || copy.Of != id)
            return Taken.Unreadable;
        var all = store.GetSetting<Dictionary<string, MyMailboxesCopy>>(MyMailboxesName) ?? new Dictionary<string, MyMailboxesCopy>(StringComparer.Ordinal);
        if (all.TryGetValue(id, out var have) && KeepsTheOneItOpens(key => MyMailboxes.Open(have, key) is not null, key => MyMailboxes.Open(copy, key) is not null))
            return Taken.Same;
        all[id] = copy;
        store.SetSetting(MyMailboxesName, all);
        return Taken.Changed;
    }
}
