using Webignite.Core.Calendar;
using Webignite.Core.Finance;
using Webignite.Core.Mail;

namespace Webignite.Core.Overview;

/// <summary>One of the headline cards on Overview: a figure, a line under it, and whether it needs doing now.</summary>
public sealed record HeadlineCard(string Figure, string Line, bool Problem);

/// <summary>
/// The headline cards for an assistant's day: what needs fixing in the diaries, receipts still to get in, and what
/// waits on someone's decision. Each is worked out from what is in the app, the same way the pages themselves do.
/// </summary>
public static class AssistantCards
{
    /// <summary>How long a card spend may go without its receipt before it is late.</summary>
    public static readonly TimeSpan ReceiptWithin = TimeSpan.FromHours(24);

    /// <summary>How far back spends are looked at for missing receipts.</summary>
    public const int ReceiptDays = 60;

    /// <summary>"3": the diary problems over the days checked, the serious ones counted, the rest named after.</summary>
    public static HeadlineCard Diary(IReadOnlyList<DiaryFlag> flags, int days)
    {
        var serious = flags.Where(f => f.Serious).ToList();
        if (flags.Count == 0)
            return new("0", $"Nothing to fix in the next {days} days.", false);
        var parts = new List<string>();
        void Add(DiaryFlagKind kind, string one, string many)
        {
            var n = flags.Count(f => f.Kind == kind);
            if (n > 0)
                parts.Add(Wording.Count(n, one, many));
        }
        Add(DiaryFlagKind.Clash, "clash", "clashes");
        Add(DiaryFlagKind.NoJoinLink, "call with no link", "calls with no link");
        Add(DiaryFlagKind.NoOneInvited, "meeting with nobody invited", "meetings with nobody invited");
        Add(DiaryFlagKind.NoTravelTime, "visit with no time to travel", "visits with no time to travel");
        Add(DiaryFlagKind.NoAgenda, "meeting with no agenda", "meetings with no agenda");
        return new(serious.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), string.Join(", ", parts) + $", next {days} days.", serious.Count > 0);
    }

    /// <summary>Card spends with no receipt, the late ones (past the 24 hours) first in the line.</summary>
    public static HeadlineCard Receipts(IEnumerable<MoneyEntry> entries, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var missing = entries.Where(e => e.Kind == EntryKind.Expense && e.Receipt is null && e.BillId is null
            && e.Date > today.AddDays(-ReceiptDays) && e.Date <= today).ToList();
        if (missing.Count == 0)
            return new("0", "Every spend has its receipt.", false);
        var late = missing.Count(e => now - e.Date.ToDateTime(TimeOnly.MinValue) > ReceiptWithin);
        var oldest = today.DayNumber - missing.Min(e => e.Date).DayNumber;
        var line = late == 0
            ? $"{Wording.Count(missing.Count, "spend is", "spends are")} still in the 24 hours."
            : $"{late} {(late == 1 ? "is" : "are")} past the 24 hours; the oldest is {Wording.Days(oldest)} old.";
        return new(missing.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), line, late > 0);
    }

    /// <summary>Mail in the decision group that nobody has answered yet: the count, and the newest one's subject.</summary>
    public static HeadlineCard Decisions(IEnumerable<MailSummary> inbox, string keyword)
    {
        var waiting = inbox.Where(m => !m.Answered && m.Keywords.Contains(keyword, StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(m => m.Date).ToList();
        if (waiting.Count == 0)
            return new("0", "Nothing waiting on a decision.", false);
        var first = waiting[0];
        var from = first.From?.Display is { Length: > 0 } who ? who + ": " : "";
        var more = waiting.Count > 1 ? $" and {waiting.Count - 1} more" : "";
        return new(waiting.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), $"{from}{first.Subject}{more}.", true);
    }

    /// <summary>The keyword of the mail group named for decisions ("Needs a decision"), or null when there is none.</summary>
    public static string? DecisionKeyword(IEnumerable<MailCategory> categories) =>
        categories.FirstOrDefault(c => c.Name.Contains("decision", StringComparison.OrdinalIgnoreCase))?.Keyword;
}
