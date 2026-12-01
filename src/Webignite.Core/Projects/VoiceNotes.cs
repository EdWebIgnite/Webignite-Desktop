using System.Text.RegularExpressions;

namespace Webignite.Core.Projects;

/// <summary>
/// A voice note made into tasks: its words (transcribed on this PC, or pasted from a phone that already wrote them
/// out) split into one task per thing asked, each read like the add box does (a day, a time, @who, #project, !), so
/// "Book Sam's train to London for Thursday, and remind Alex about the school forms tomorrow" is two tasks. The
/// person ticks the ones to add; nothing is added by itself.
/// </summary>
public static partial class VoiceNotes
{
    [GeneratedRegex(@"(?<=[.!?;])\s+|\n+|,?\s+\b(?:and then|and also|also|then|after that|next|another thing|oh and)\b\s*,?\s*|,\s+and\s+(?=(?:can you|could you|please|remind|book|call|send|email|ring|order|pay|chase|ask|check|sort|buy|get|move|cancel|arrange)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex Breaks();

    [GeneratedRegex(@"^(?:um+|uh+|er+|so|okay|ok|right|hi|hey|hiya|morning|afternoon|also|and then|and also|then|oh and|and)\b[,.]?\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Filler();

    [GeneratedRegex(@"^(?:can you|could you|would you|please|i need you to|i'd like you to|we need to|you need to|don't forget to|make sure (?:you )?)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex Asking();

    [GeneratedRegex(@"^(?:thanks|thank you|cheers|that's (?:it|all)|bye|speak soon|ta)\b|^(?:it's|it is|this is) \w+$", RegexOptions.IgnoreCase)]
    private static partial Regex SignOff();

    /// <summary>The things asked, each as the words of one task, with greetings, fillers and sign-offs left out.</summary>
    public static IReadOnlyList<string> Split(string transcript)
    {
        var tasks = new List<string>();
        foreach (var raw in Breaks().Split(transcript))
        {
            var part = raw.Trim().Trim('.', ',', ';', '!', '?', ' ');
            for (var before = ""; before != part;)
            {
                before = part;
                part = Filler().Replace(part, "").Trim();
            }
            if (SignOff().IsMatch(part))
                continue;
            part = Asking().Replace(part, "").Trim().TrimEnd('.', '?', '!');
            if (part.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 2)
                continue;
            tasks.Add(char.ToUpperInvariant(part[0]) + part[1..]);
        }
        return tasks;
    }
}
