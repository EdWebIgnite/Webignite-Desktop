using System.Globalization;
using System.Text.RegularExpressions;
using Webignite.Core.Calendar;

namespace Webignite.Core.Mail;

/// <summary>What to do with a request for time.</summary>
public enum MeetingAnswer { Accept, SuggestTime, Delegate, Decline }

/// <summary>A mail asking for time, how urgent and important it is, and the answer that gives.</summary>
public sealed record MeetingAsk(MailSummary Mail, bool Urgent, bool Important, MeetingAnswer Answer, string Why);

/// <summary>
/// The meeting request matrix: who is asking and how soon they want it give Accept (urgent and important),
/// Suggest a time (important, not urgent), Delegate (urgent, not important) or Decline (neither), with a reply
/// drafted for the person to read and send. Nothing is sent and nothing goes in a diary from here.
/// </summary>
public static partial class MeetingRequests
{
    [GeneratedRegex(@"\b(today|tomorrow|asap|urgent(ly)?|this week|as soon as|first thing|end of (the )?day|time[- ]sensitive)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Soon();

    /// <summary>The working day free times are offered in, in the diaries' time.</summary>
    public static readonly TimeOnly DayStarts = new(9, 0), DayEnds = new(17, 30);

    /// <summary>
    /// Sorts a request: urgent when it asks for today, tomorrow or soon; important when it comes from someone who
    /// matters (the people worked for, their clients and contacts, or marked Important).
    /// </summary>
    public static MeetingAsk Sort(MailSummary mail, IReadOnlyCollection<string> importantAddresses)
    {
        var urgent = Soon().IsMatch(mail.Subject + " " + mail.Preview);
        var address = mail.From?.Address ?? "";
        var important = mail.Flagged || (address.Length > 0 && importantAddresses.Contains(address, StringComparer.OrdinalIgnoreCase));
        var (answer, why) = (urgent, important) switch
        {
            (true, true) => (MeetingAnswer.Accept, "Someone who matters, and soon"),
            (false, true) => (MeetingAnswer.SuggestTime, "Someone who matters; it can wait for a good time"),
            (true, false) => (MeetingAnswer.Delegate, "Soon, but someone else can take it"),
            _ => (MeetingAnswer.Decline, "Neither soon nor from someone who matters"),
        };
        return new MeetingAsk(mail, urgent, important, answer, why);
    }

    public static string Label(MeetingAnswer answer) => answer switch
    {
        MeetingAnswer.Accept => "Accept",
        MeetingAnswer.SuggestTime => "Suggest a time",
        MeetingAnswer.Delegate => "Delegate",
        _ => "Decline",
    };

    /// <summary>
    /// Free times on the next working days in one diary, each <paramref name="minutes"/> long, between 9:00 and
    /// 17:30 in the diaries' time, clear of everything already in it. The first few, soonest first.
    /// </summary>
    public static IReadOnlyList<(DateOnly Day, TimeOnly Start)> FreeTimes(IReadOnlyList<CalendarEvent> events, string? diary, DateOnly from, int minutes = 30, int count = 3)
    {
        var found = new List<(DateOnly, TimeOnly)>();
        for (var day = from; found.Count < count && day < from.AddDays(14); day = day.AddDays(1))
        {
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                continue;
            var busy = events.Where(e => e.Date == day && (diary is null || e.Calendar == diary)).ToList();
            if (busy.Any(e => e.Start is null))
                continue; // a day off, a holiday or a trip
            for (var at = DayStarts; at.AddMinutes(minutes) <= DayEnds && found.Count < count; at = at.AddMinutes(30))
            {
                var end = at.AddMinutes(minutes);
                if (busy.All(e => e.End is not { } eEnd || eEnd <= at || e.Start >= end))
                {
                    found.Add((day, at));
                    at = at.AddMinutes(90); // spread the offers through the day
                }
            }
        }
        return found;
    }

    /// <summary>The reply to draft for an answer: polite, short, and signed by the assistant for the person they work for.</summary>
    public static (string Subject, string Body) Reply(MeetingAsk ask, MeetingAnswer answer, string myName, string forName,
        IReadOnlyList<(DateOnly Day, TimeOnly Start)> free, string zoneLabel)
    {
        var first = SavedReplies.FirstName(ask.Mail.From, null) ?? "there";
        var subject = ask.Mail.Subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) ? ask.Mail.Subject : "Re: " + ask.Mail.Subject;
        string Times() => free.Count == 0 ? "a time that suits you next week"
            : string.Join("\n", free.Select(f => "- " + f.Day.ToString("dddd d MMMM", CultureInfo.InvariantCulture) + " at " + f.Start.ToString("HH:mm", CultureInfo.InvariantCulture) + " " + zoneLabel));
        var body = answer switch
        {
            MeetingAnswer.Accept => $"Hi {first},\n\nThank you. {forName} can do that, and I'll send a calendar invitation to confirm.\n\nKind regards,\n{myName}\nfor {forName}",
            MeetingAnswer.SuggestTime => $"Hi {first},\n\nThank you for getting in touch. {forName} would be glad to meet. Would one of these suit?\n\n{Times()}\n\nKind regards,\n{myName}\nfor {forName}",
            MeetingAnswer.Delegate => $"Hi {first},\n\nThank you. {forName} isn't free for this, so I've passed it on to a colleague who can help, and they'll be in touch shortly.\n\nKind regards,\n{myName}\nfor {forName}",
            _ => $"Hi {first},\n\nThank you for thinking of {forName}. Unfortunately they can't take this on at the moment, but please do keep in touch.\n\nKind regards,\n{myName}\nfor {forName}",
        };
        return (subject, body);
    }
}
