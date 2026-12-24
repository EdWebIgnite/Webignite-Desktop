using System.Globalization;

namespace Webignite.Core.Mail;

/// <summary>
/// "Nudge me if no reply in N days", ticked beside Send later: the sent mail always counts as waiting for a reply,
/// after its own number of days. Kept by the mail's Message-ID.
/// </summary>
public sealed record ReplyNudge(string MessageId, int Days, DateTimeOffset Sent);

/// <summary>An answer that came into an inbox: the mail it answers, by Message-ID, and who it is from.</summary>
public sealed record AnswerSeen(string MessageId, string From);

/// <summary>Sent mail waited on: the nudges asked for and the mail the person said to stop waiting for. Kept on this PC.</summary>
public sealed record WaitingSettings
{
    public IReadOnlyList<ReplyNudge> Nudges { get; init; } = [];

    /// <summary>Message-IDs of sent mail the person stopped waiting for.</summary>
    public IReadOnlyList<string> Stopped { get; init; } = [];

    /// <summary>
    /// The answers that came in, newest last (<see cref="Unanswered.AnswersKept"/> of them), so one deleted since, or
    /// moved to a folder this PC doesn't read, still counts.
    /// </summary>
    public IReadOnlyList<AnswerSeen> Answers { get; init; } = [];
}

/// <summary>A sent mail that has had no answer: who it went to, how long ago, and whether a nudge was asked for.</summary>
public sealed record UnansweredMail(MailSummary Mail, int Days, bool Nudged)
{
    public string To => Mail.To.Count == 0 ? "them" : Recipients.Short(Mail.To);
}

/// <summary>
/// Waiting for a reply: sent mail from the last two weeks that asked something and has had no answer. A sent mail
/// counts when nobody it went to has written in the same conversation since (a reply to it, or a mail with the same
/// subject from one of them), no later mail of yours in the conversation took over, it isn't automatic, a
/// newsletter or to yourself, and it asked something: a question mark, or words such as "could you", "please",
/// "let me know" or "can you". A mail with a nudge always counts, after its own days. Used by the morning sweep,
/// Mail's Waiting for a reply and the connector.
/// </summary>
public static class Unanswered
{
    /// <summary>How far back sent mail is looked at.</summary>
    public const int LookBackDays = 14;

    /// <summary>Days with no answer before a mail counts, unless a nudge says otherwise.</summary>
    public const int DefaultDays = 3;

    /// <summary>More people than this on a mail makes it a mailing, not a question to someone.</summary>
    public const int MostRecipients = 8;

    private static readonly string[] AskingWords =
    [
        "could you", "can you", "would you", "will you", "please", "let me know", "let us know", "get back to me", "are you able",
        "do you", "did you", "have you", "when can", "any update", "look forward to hearing", "awaiting your", "confirm",
    ];

    private static readonly string[] AutomaticNames = ["noreply", "no-reply", "donotreply", "do-not-reply", "mailer-daemon", "postmaster", "notifications", "bounce"];

    private static readonly string[] NewsletterWords = ["unsubscribe", "newsletter", "view in your browser", "view this email in your browser"];

    /// <summary>Whether the words ask for an answer: a question mark, or a word that asks.</summary>
    public static bool ExpectsReply(string subject, string text)
    {
        var all = (subject + "\n" + text).ToLowerInvariant();
        return all.Contains('?', StringComparison.Ordinal) || AskingWords.Any(w => all.Contains(w, StringComparison.Ordinal));
    }

    /// <summary>An address that never reads its mail: noreply, mailer-daemon and the like.</summary>
    public static bool IsAutomatic(string address)
    {
        var local = address.Split('@')[0].ToLowerInvariant();
        return AutomaticNames.Any(n => local == n || local.StartsWith(n, StringComparison.Ordinal));
    }

    /// <summary>
    /// An out-of-office or other automatic answer, by the words its mail program puts first ("Automatic reply:",
    /// "Out of Office:", "Autoreply"): it isn't the person answering, so the mail is still waited on.
    /// </summary>
    public static bool IsAutoReply(MailSummary mail)
    {
        var subject = mail.Subject.TrimStart();
        return AutoReplyWords.Any(w => subject.StartsWith(w, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] AutoReplyWords =
        ["Automatic reply", "Auto reply", "Auto-reply", "Autoreply", "Auto:", "Out of office", "Out of the office", "Abwesenheitsnotiz", "Automatisch antwoord", "Réponse automatique"];

    /// <summary>A mailing rather than a mail to someone: many people on it, or the words a newsletter carries.</summary>
    public static bool IsMailing(MailSummary mail, string text) =>
        mail.To.Count + mail.Cc.Count > MostRecipients || NewsletterWords.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The sent mail still waiting for an answer, longest waited first. <paramref name="text"/> gives a sent mail's
    /// words when they are on this PC (its preview is used otherwise).
    /// </summary>
    public static IReadOnlyList<UnansweredMail> Find(IEnumerable<MailSummary> sent, IEnumerable<MailSummary> received, IReadOnlyCollection<string> ownAddresses,
        WaitingSettings waiting, DateTimeOffset now, int afterDays = DefaultDays, Func<MailSummary, string?>? text = null)
    {
        var own = ownAddresses.Select(Key).ToHashSet(StringComparer.Ordinal);
        var stopped = waiting.Stopped.Select(s => s.Trim()).ToHashSet(StringComparer.Ordinal);
        var nudges = waiting.Nudges.GroupBy(n => n.MessageId.Trim(), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        var answers = waiting.Answers.ToLookup(a => a.MessageId.Trim(), a => Key(a.From), StringComparer.Ordinal);
        var since = now.AddDays(-LookBackDays);
        var mine = sent.Where(m => m.Date >= since && m.Date <= now).ToList();
        var incoming = received.Where(m => m.Date >= since && m.From is not null).ToList();
        var found = new List<UnansweredMail>();
        foreach (var mail in mine)
        {
            var id = mail.MessageId?.Trim() ?? "";
            if (id.Length > 0 && stopped.Contains(id))
                continue;
            var to = mail.To.Concat(mail.Cc).Select(p => Key(p.Address)).Where(a => a.Length > 0 && !own.Contains(a)).ToHashSet(StringComparer.Ordinal);
            if (to.Count == 0 || to.All(IsAutomatic))
                continue;
            var nudge = id.Length > 0 ? nudges.GetValueOrDefault(id) : null;
            var words = text?.Invoke(mail) ?? mail.Preview;
            if (nudge is null && (IsMailing(mail, words) || !ExpectsReply(mail.Subject, words)))
                continue;
            var days = (int)(now - mail.Date).TotalDays;
            if (days < (nudge?.Days ?? afterDays))
                continue;
            if (id.Length > 0 && answers[id].Any(to.Contains))
                continue;
            bool SameConversation(MailSummary other) => Unanswered.SameConversation(mail, other);
            // An answer from anyone it went to, or a later mail of yours in the same conversation that is now the one waited on.
            if (incoming.Any(r => r.Date > mail.Date && to.Contains(Key(r.From!.Address)) && SameConversation(r) && !IsAutoReply(r)))
                continue;
            if (mine.Any(m => m.Date > mail.Date && !ReferenceEquals(m, mail) && SameConversation(m) && m.To.Concat(m.Cc).Any(p => to.Contains(Key(p.Address)))))
                continue;
            found.Add(new UnansweredMail(mail, days, nudge is not null));
        }
        return [.. found.OrderByDescending(f => f.Days).ThenBy(f => f.Mail.Date)];
    }

    private static bool SameConversation(MailSummary mail, MailSummary other)
    {
        var id = mail.MessageId?.Trim() ?? "";
        return (id.Length > 0 && string.Equals(other.InReplyTo?.Trim(), id, StringComparison.Ordinal))
            || (MailThreads.Topic(mail.Subject) is { Length: > 0 } topic && MailThreads.Topic(other.Subject) == topic);
    }

    /// <summary>One line for a list: "Daniel Ashby, 4 days: Snagging dates".</summary>
    public static string Line(UnansweredMail mail) => $"{mail.To}, {Wording.Days(mail.Days)}: {(mail.Mail.Subject.Length > 0 ? mail.Mail.Subject : "(no subject)")}";

    /// <summary>A short, polite chase, as a reply in the same conversation. Text to people is written the invariant way.</summary>
    public static (string Subject, string Body) Chase(UnansweredMail mail, string myName)
    {
        var first = mail.Mail.To.FirstOrDefault() is { } person
            ? (person.Name?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "there")
            : "there";
        var subject = MailThreads.IsReply(mail.Mail.Subject) ? mail.Mail.Subject : "Re: " + mail.Mail.Subject;
        var when = mail.Mail.Date.ToString("dddd d MMMM", CultureInfo.InvariantCulture);
        return (subject, $"Hi {first},\n\nJust following up on my mail of {when}. Could you let me know when you have a moment?\n\nThank you,\n{myName}");
    }

    /// <summary>Waiting for this mail stopped: kept by its Message-ID.</summary>
    public static WaitingSettings Stop(WaitingSettings waiting, MailSummary mail) =>
        mail.MessageId is not { Length: > 0 } id || waiting.Stopped.Contains(id.Trim()) ? waiting
            : waiting with { Stopped = [.. waiting.Stopped.TakeLast(499), id.Trim()] };

    /// <summary>Waiting again, for Undo.</summary>
    public static WaitingSettings Resume(WaitingSettings waiting, MailSummary mail) =>
        waiting with { Stopped = [.. waiting.Stopped.Where(s => s != mail.MessageId?.Trim())] };

    /// <summary>A nudge asked for as the mail went; ones older than the look-back are let go.</summary>
    public static WaitingSettings Nudge(WaitingSettings waiting, string messageId, int days, DateTimeOffset sent) =>
        waiting with
        {
            Nudges = [.. waiting.Nudges.Where(n => n.Sent > sent.AddDays(-LookBackDays - 30) && n.MessageId != messageId), new ReplyNudge(messageId.Trim(), Math.Clamp(days, 1, LookBackDays), sent)],
        };

    /// <summary>How many answers are remembered: far more than two weeks of them.</summary>
    public const int AnswersKept = 500;

    /// <summary>The answers among mail that just came in, remembered. Automatic answers don't count. The same settings when there are none.</summary>
    public static WaitingSettings Answered(WaitingSettings waiting, IEnumerable<MailSummary> arrived)
    {
        var known = waiting.Answers.ToHashSet();
        var found = arrived.Where(m => m.InReplyTo is { Length: > 0 } && m.From is not null && !IsAutoReply(m))
            .Select(m => new AnswerSeen(m.InReplyTo!.Trim(), Key(m.From!.Address))).Where(known.Add).ToList();
        return found.Count == 0 ? waiting : waiting with { Answers = [.. waiting.Answers.Concat(found).TakeLast(AnswersKept)] };
    }

    /// <summary>
    /// The answers to one sent mail among mail the server found (<see cref="MailAsks"/>), remembered as if they had come in
    /// here: from someone it went to, in the same conversation, after it. The same settings when there are none.
    /// </summary>
    public static WaitingSettings AnsweredBy(WaitingSettings waiting, MailSummary mail, IEnumerable<MailSummary> found)
    {
        if (mail.MessageId?.Trim() is not { Length: > 0 } id)
            return waiting;
        var to = mail.To.Concat(mail.Cc).Select(p => Key(p.Address)).ToHashSet(StringComparer.Ordinal);
        var known = waiting.Answers.ToHashSet();
        var answers = found.Where(m => m.From is { } from && to.Contains(Key(from.Address)) && m.Date > mail.Date && SameConversation(mail, m) && !IsAutoReply(m))
            .Select(m => new AnswerSeen(id, Key(m.From!.Address))).Where(known.Add).ToList();
        return answers.Count == 0 ? waiting : waiting with { Answers = [.. waiting.Answers.Concat(answers).TakeLast(AnswersKept)] };
    }

    private static string Key(string address) => address.Trim().ToLowerInvariant();
}
