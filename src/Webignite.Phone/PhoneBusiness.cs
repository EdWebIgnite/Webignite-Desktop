using Webignite.Core.Sync;

namespace Webignite.Phone;

/// <summary>
/// The business on the phone: clients, the people in Contacts, quotes and invoices, and my tasks and calendar as my PC
/// has them (<see cref="Webignite.Core.Projects.MyWorkCopy"/>, <see cref="Webignite.Core.Calendar.MyCalendarCopy"/>), read from the sync server. The
/// phone changes none of them there: what is done on it goes to my PC (<see cref="PhoneQueue"/>), which does it. The
/// team, names and the PC's shared settings come too, for the currency and who is who.
/// </summary>
public static class PhoneBusiness
{
    /// <summary>What the phone takes from the sync server; everything else there (shared projects, chat, the books) is skipped.</summary>
    public static readonly IReadOnlySet<string> Takes = new HashSet<string>(StringComparer.Ordinal)
    {
        SyncKinds.Team, SyncKinds.Person, SyncKinds.Setting, SyncKinds.Document, SyncKinds.Client, SyncKinds.Contact,
        SyncKinds.MyWork, SyncKinds.MyCalendar, SyncKinds.MyMailboxes, SyncKinds.PhoneAnswers,
    };

    /// <summary>The kinds taken, as one line; when a newer Ignis takes more, the phone reads the server again from the start.</summary>
    public static string TakesKey => string.Join(',', Takes.Order(StringComparer.Ordinal));

    /// <summary>
    /// How many records the phone asks the sync server for at a time: a fifth of what a PC takes, so a page is small
    /// enough to arrive whole on a cell line.
    /// </summary>
    public const int PullAtMost = 100;

    /// <summary>
    /// How long the phone waits for a page. A page can still be megabytes (files others shared are in the same list, and
    /// are only skipped once they're here), which a slow line needs minutes for; at the PC's half minute the same page
    /// would be asked for again and again and nothing after it would ever come.
    /// </summary>
    public static readonly TimeSpan PullWait = TimeSpan.FromMinutes(3);

    /// <summary>How long what came over counts as fresh: opening Clients, Billing, My day or Calendar after that brings the changes first.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);

    /// <summary>Whether it's time to bring the changes over again.</summary>
    public static bool Due(DateTimeOffset? lastSynced, DateTimeOffset now) => lastSynced is not { } last || now - last >= Fresh;
}
