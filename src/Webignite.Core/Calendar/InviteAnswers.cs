using System.Globalization;
using System.Text;
using Webignite.Core.Mail;

namespace Webignite.Core.Calendar;

/// <summary>What the person says to an invite.</summary>
public enum InviteAnswer { Accepted, Maybe, Declined }

/// <summary>The mail that answers an invite: who organised it, the words, and the calendar part their calendar reads.</summary>
public sealed record InviteReply(MailPerson To, string Subject, string Body, string Calendar);

/// <summary>An invite that was answered: its own id, the one date it was about (null for all of it), what was said and when.</summary>
public sealed record InviteAnswered(string InviteId, DateOnly? OneDate, InviteAnswer Answer, DateTimeOffset At);

/// <summary>
/// Answering an invite (iTIP, RFC 5546): a mail to the organiser with a calendar part of its own (METHOD:REPLY) that
/// names the meeting by its id and says accepted, tentative or declined, so Outlook, Google and Apple tick the person
/// off by themselves. Only the invite's own lines are sent back, never its notes or who else is invited.
/// </summary>
public static class InviteAnswers
{
    /// <summary>How many answers are remembered.</summary>
    public const int Kept = 300;

    // What of the invite goes back as it came: which meeting, which date of it, and which version of it.
    private static readonly string[] SentBack = ["UID", "SEQUENCE", "RECURRENCE-ID", "SUMMARY", "DTSTART", "DTEND", "DURATION", "ORGANIZER"];

    /// <summary>
    /// The answer to an invite, or null when it can't be answered: it isn't a request, says no organiser, or was
    /// organised from one of the person's own mailboxes.
    /// </summary>
    /// <param name="mine">Every address of the person's, so the one that was invited is the one that answers.</param>
    /// <param name="mailbox">The mailbox the invite came to: answers when none of <paramref name="mine"/> is on the invite.</param>
    public static InviteReply? Reply(string? calendar, IReadOnlyCollection<string> mine, string mailbox, string? myName, InviteAnswer answer, DateTimeOffset now)
    {
        if (InviteText.Read(calendar) is not { Method: "REQUEST" } invite || invite.First("UID") is not { Value.Length: > 0 }
            || Organiser(invite) is not { } organiser || mine.Append(mailbox).Contains(organiser.Address, StringComparer.OrdinalIgnoreCase))
            return null;
        var me = invite.Lines.Where(l => l.Name == "ATTENDEE").Select(Address).OfType<string>().FirstOrDefault(a => mine.Contains(a, StringComparer.OrdinalIgnoreCase)) ?? mailbox;
        var name = new string([.. (myName ?? "").Where(c => c != '"' && !char.IsControl(c))]).Trim();
        var state = answer switch { InviteAnswer.Accepted => "ACCEPTED", InviteAnswer.Maybe => "TENTATIVE", _ => "DECLINED" };
        List<string> lines =
        [
            "BEGIN:VCALENDAR", "PRODID:-//Webignite//Ignis//EN", "VERSION:2.0", "CALSCALE:GREGORIAN", "METHOD:REPLY",
            .. invite.Zones,
            "BEGIN:VEVENT",
            .. invite.Lines.Where(l => SentBack.Contains(l.Name)).DistinctBy(l => l.Name).Select(l => l.Raw),
            .. invite.First("SEQUENCE") is null ? ["SEQUENCE:0"] : Array.Empty<string>(),
            "DTSTAMP:" + now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture),
            $"ATTENDEE;{(name.Length > 0 ? $"CN=\"{name}\";" : "")}PARTSTAT={state}:mailto:{me}",
            "END:VEVENT", "END:VCALENDAR",
        ];
        var title = invite.First("SUMMARY") is { } summary && InviteText.Unescape(summary.Value).ReplaceLineEndings(" ") is { Length: > 0 } said ? said : "Meeting";
        return new InviteReply(organiser,
            (answer switch { InviteAnswer.Accepted => "Accepted: ", InviteAnswer.Maybe => "Maybe: ", _ => "Declined: " }) + title,
            answer switch
            {
                InviteAnswer.Accepted => "Thank you for the invite. I'll be there.",
                InviteAnswer.Maybe => "Thank you for the invite. I'm not sure yet that I can make it.",
                _ => "Thank you for the invite. I can't make it.",
            },
            string.Concat(lines.Select(Fold)));
    }

    /// <summary>Who organised the meeting, when the invite names them by an address.</summary>
    internal static MailPerson? Organiser(InviteText invite) => invite.First("ORGANIZER") is { } line && Address(line) is { } address
        ? new MailPerson(InviteText.Parameter(line.Parameters, "CN") is { Length: > 0 } name && !name.Contains('@', StringComparison.Ordinal) ? name : null, address) : null;

    // The one plain address in a mailto: line, or null for anything else.
    private static string? Address(InviteLine line)
    {
        var value = line.Value.Trim();
        if (!value.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            return null;
        return Recipients.Parse(value[7..]) is { Bad.Count: 0, People: [{ } only] } ? only.Address : null;
    }

    /// <summary>What was last said to this invite, when it was said after this mail about it came. A newer mail (the meeting moved) asks again.</summary>
    public static InviteAnswer? Said(IEnumerable<InviteAnswered> answers, MeetingInvite invite, DateTimeOffset mailDate) =>
        answers.LastOrDefault(a => a.InviteId == invite.InviteId && a.OneDate == invite.OneDate && a.At >= mailDate)?.Answer;

    /// <summary>The answers with this one in them, the last to an invite counting.</summary>
    public static IReadOnlyList<InviteAnswered> With(IEnumerable<InviteAnswered> answers, InviteAnswered answer) =>
        [.. answers.Where(a => a.InviteId != answer.InviteId || a.OneDate != answer.OneDate).Append(answer).TakeLast(Kept)];

    // A line may be at most 75 bytes long: the rest goes on the next, after a space.
    private static string Fold(string line)
    {
        var folded = new StringBuilder();
        var used = 0;
        foreach (var rune in line.EnumerateRunes())
        {
            if (used + rune.Utf8SequenceLength > 74)
            {
                folded.Append("\r\n ");
                used = 1;
            }
            folded.Append(rune.ToString());
            used += rune.Utf8SequenceLength;
        }
        return folded.Append("\r\n").ToString();
    }
}
