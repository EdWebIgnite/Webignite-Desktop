using System.Globalization;
using System.Text.RegularExpressions;
using Webignite.Core.Tasks;

namespace Webignite.Core.Mail;

/// <summary>One mail of a conversation as the summary reads it: who wrote it, when, and its words.</summary>
public sealed record ThreadMessage(string? FromName, string FromAddress, DateTimeOffset Date, string Text);

/// <summary>What one person said: their name and the sentence.</summary>
public sealed record ThreadLine(string Who, string Said);

/// <summary>A date the conversation names: the day, the words, and who wrote them.</summary>
public sealed record ThreadDate(DateOnly Day, string Words, string Who);

/// <summary>A few lines about a conversation: who is in it, who wants what, what was agreed, what is still open, the dates.</summary>
public sealed record ThreadSummary
{
    public IReadOnlyList<string> People { get; init; } = [];
    public int Count { get; init; }
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public IReadOnlyList<ThreadLine> Wants { get; init; } = [];
    public IReadOnlyList<ThreadLine> Agreed { get; init; } = [];
    public IReadOnlyList<ThreadLine> Open { get; init; } = [];
    public IReadOnlyList<ThreadDate> Dates { get; init; } = [];
}

/// <summary>
/// A summary of a mail conversation worked out on this PC, with no assistant: who is in it, the latest ask from each
/// person (questions and "can you", "please", "I need"), what was agreed (agreed, confirmed, booked, go ahead), the asks
/// nobody has settled since, and the dates named (read with <see cref="DueFromText"/>). Quoted mail and signatures are
/// left out first. Claude can write a better one through the connector's thread_summary_request; either way it is only
/// shown, copied or put in a draft, never sent. Text is English, dates written with the invariant culture, as a brief
/// to the people worked for is sent.
/// </summary>
public static partial class ThreadSummaries
{
    /// <summary>A conversation this long is worth summarising: three mails or more.</summary>
    public const int WorthFrom = 3;

    public static bool WorthIt(int mails) => mails >= WorthFrom;

    private const int Longest = 160;

    public static ThreadSummary Summarise(IReadOnlyList<ThreadMessage> mail, IEnumerable<string> ownAddresses, bool? dayFirst)
    {
        var own = ownAddresses.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ordered = mail.OrderBy(m => m.Date).ToList();
        if (ordered.Count == 0)
            return new ThreadSummary();
        string Who(ThreadMessage m) => own.Contains(m.FromAddress) ? "You" : Name(m.FromName, m.FromAddress);

        var people = ordered.Select(Who).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var asks = new List<(int At, ThreadLine Line, string Address)>();
        var agreed = new List<(int At, ThreadLine Line, string Address)>();
        var dates = new List<ThreadDate>();
        for (var i = 0; i < ordered.Count; i++)
        {
            var message = ordered[i];
            var who = Who(message);
            var fresh = Fresh(message.Text);
            var sentences = Sentences(fresh);
            if (sentences.FirstOrDefault(IsAsk) is { } ask)
                asks.Add((i, new ThreadLine(who, Short(ask)), message.FromAddress));
            foreach (var decision in sentences.Where(IsDecision))
                agreed.Add((i, new ThreadLine(who, Short(decision)), message.FromAddress));
            var written = DateOnly.FromDateTime(message.Date.Date);
            foreach (var found in DueFromText.All(fresh, written, dayFirst))
                dates.Add(new ThreadDate(found.Due, found.Phrase, who));
        }

        // Each person's latest ask; it is still open when nobody else agreed or settled anything after it.
        var latest = asks.GroupBy(a => a.Address, StringComparer.OrdinalIgnoreCase).Select(g => g.Last()).OrderBy(a => a.At).ToList();
        var open = latest.Where(a => !agreed.Any(d => d.At > a.At && !d.Address.Equals(a.Address, StringComparison.OrdinalIgnoreCase))).ToList();
        return new ThreadSummary
        {
            People = people,
            Count = ordered.Count,
            From = DateOnly.FromDateTime(ordered[0].Date.Date),
            To = DateOnly.FromDateTime(ordered[^1].Date.Date),
            Wants = [.. latest.Select(a => a.Line)],
            Agreed = [.. agreed.TakeLast(3).Select(a => a.Line)],
            Open = [.. open.Select(a => a.Line)],
            Dates = [.. dates.GroupBy(d => d.Day).Select(g => g.Last()).OrderBy(d => d.Day).Take(5)],
        };
    }

    /// <summary>The summary as a few lines of plain text, for the panel, Copy and a brief.</summary>
    public static string Text(ThreadSummary summary)
    {
        if (summary.Count == 0)
            return "";
        var lines = new List<string>
        {
            $"Between {Join(summary.People)} ({Wording.Count(summary.Count, "mail")}, {Span(summary.From, summary.To)}).",
        };
        void Block(string title, IEnumerable<string> items)
        {
            var list = items.ToList();
            if (list.Count == 0)
                return;
            lines.Add("");
            lines.Add(title);
            lines.AddRange(list.Select(i => "- " + i));
        }
        Block("Who wants what:", summary.Wants.Select(w => $"{w.Who}: {w.Said}"));
        Block("Agreed:", summary.Agreed.Select(a => $"{a.Who}: {a.Said}"));
        Block("Still open:", summary.Open.Count == 0 && summary.Wants.Count > 0 ? ["Nothing, as far as the mail says."] : summary.Open.Select(o => $"{o.Who}: {o.Said}"));
        Block("Dates:", summary.Dates.Select(d => $"{Day(d.Day)}: \"{d.Words}\" ({d.Who})"));
        return string.Join("\n", lines);
    }

    /// <summary>A short mail to one of the people worked for, with the summary in it: subject and body.</summary>
    public static (string Subject, string Body) Brief(ThreadSummary summary, string subject, string toName)
    {
        var topic = MailThreads.Topic(subject) is { Length: > 0 } ? StripPrefixes(subject) : "a conversation";
        var first = toName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? toName;
        return ($"Catch-up: {topic}",
            $"Hi {first},\n\nA quick summary of the conversation about {topic}, so you don't have to read it all:\n\n{Text(summary)}\n\nLet me know if you'd like me to do anything about it.");
    }

    /// <summary>
    /// The newest part of a mail's words: quoted mail ("&gt;" lines, "On ... wrote:", Outlook's "From:" block) and
    /// what follows a sign-off (Thanks, Kind regards) are left out.
    /// </summary>
    public static string Fresh(string text) => Newest(text, toSignOff: true);

    /// <summary>A mail's own words, sign-off and all, without the mail quoted under them.</summary>
    public static string WithoutQuoted(string text) => Newest(text, toSignOff: false);

    private static string Newest(string text, bool toSignOff)
    {
        var kept = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('>'))
                continue;
            if (Quoted().IsMatch(line) || line.StartsWith("-----Original Message", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("________________", StringComparison.Ordinal))
                break;
            // "Thanks" before anything else is said opens the mail rather than ending it.
            if (toSignOff && SignOff().IsMatch(line) && kept.Any(k => k.Length > 0 && !Greeting().IsMatch(k)))
                break;
            kept.Add(line);
        }
        return string.Join("\n", kept).Trim();
    }

    /// <summary>The sentences of some words: split at full stops, question and exclamation marks, and line breaks.</summary>
    public static IReadOnlyList<string> Sentences(string text) =>
        [.. SentenceBreak().Split(text).Select(s => s.Trim()).Where(s => s.Length > 3 && !Greeting().IsMatch(s))];

    /// <summary>Whether a sentence asks for something: a question, or "can you", "please", "I need" and the like.</summary>
    public static bool IsAsk(string sentence) => sentence.TrimEnd().EndsWith('?') || AskWords().IsMatch(sentence);

    /// <summary>Whether a sentence settles something: agreed, confirmed, booked, go ahead, decided, approved.</summary>
    public static bool IsDecision(string sentence) => !sentence.TrimEnd().EndsWith('?') && DecisionWords().IsMatch(sentence);

    private static string Name(string? name, string address) =>
        string.IsNullOrWhiteSpace(name) || name.Contains('@', StringComparison.Ordinal) ? address : name.Trim().Trim('"');

    private static string Short(string sentence)
    {
        var s = string.Join(' ', sentence.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (!s.EndsWith('?') && !s.EndsWith('.') && !s.EndsWith('!'))
            s += ".";
        return s.Length <= Longest ? s : Writing.PlainText.Cut(s, Longest - 1).TrimEnd() + "…";
    }

    private static string Join(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "nobody",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };

    private static string Day(DateOnly day) => day.ToString("dddd d MMM", CultureInfo.InvariantCulture);

    private static string Span(DateOnly from, DateOnly to) => from == to
        ? from.ToString("d MMM", CultureInfo.InvariantCulture)
        : $"{from.ToString("d MMM", CultureInfo.InvariantCulture)} to {to.ToString("d MMM", CultureInfo.InvariantCulture)}";

    private static string StripPrefixes(string subject)
    {
        var s = subject.Trim();
        while (MailThreads.IsReply(s))
            s = s[(s.IndexOf(':', StringComparison.Ordinal) + 1)..].TrimStart();
        return s;
    }

    [GeneratedRegex(@"^(on .{4,120} wrote:|from:\s.+|sent from my )", RegexOptions.IgnoreCase)]
    private static partial Regex Quoted();

    [GeneratedRegex(@"^(thanks|thank you|many thanks|kind regards|best regards|regards|best|cheers|warm regards|all the best|speak soon)[,.!]*$", RegexOptions.IgnoreCase)]
    private static partial Regex SignOff();

    [GeneratedRegex(@"(?<=[.?!])\s+|\n+")]
    private static partial Regex SentenceBreak();

    [GeneratedRegex(@"^(hi|hello|dear|hey|morning|good (morning|afternoon))\b[^.?!]{0,30},?$", RegexOptions.IgnoreCase)]
    private static partial Regex Greeting();

    [GeneratedRegex(@"\b(can you|could you|would you|will you|please|i need|we need|need a|let me know|let us know|can we|could we|would it be possible|i'd like|we'd like|i would like|do you mind)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AskWords();

    [GeneratedRegex(@"\b(agreed|we agree|confirmed|i confirm|booked|go ahead|going ahead|decided|approved|accepted|settled on|let's go with|we'll go with|go with the|signed off|all sorted)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DecisionWords();
}
