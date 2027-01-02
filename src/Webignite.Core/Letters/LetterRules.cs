using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Webignite.Core.Clients;
using Webignite.Core.Writing;

namespace Webignite.Core.Letters;

/// <summary>What a letter's words are filled in with.</summary>
public sealed record LetterNames(string? Name, string? Client, string? Me, string? Business);

/// <summary>Starting a letter, filling in the client's details, and what is still open in one.</summary>
public static partial class LetterRules
{
    /// <summary>The letters Ignis comes with, for any business. What only the person knows is in [square brackets].</summary>
    public static IReadOnlyList<LetterTemplate> BuiltIn { get; } =
    [
        Made("blank", "Blank letter", "", ""),
        Made("confirm", "Confirm what we agreed", "Confirming what we agreed",
            "Thank you for your time on [date]. This letter confirms what we agreed:", "- [What we will do]", "- [What you will do]", "- [By when, and the price]",
            "If anything here differs from what you understood, please let me know by [date]. Otherwise we will go ahead on this basis."),
        Made("price", "Price change", "Change to our prices from [date]",
            "Thank you for your business. From [date] our price for [service] changes from [old price] to [new price].",
            "Work already quoted or under way stays at the price we agreed.",
            "If you have any questions, please get in touch."),
        Made("end", "End an agreement", "Notice to end our agreement",
            "Please accept this letter as notice that we are ending our agreement for [service], dated [date].",
            "As the agreement asks for [notice period] notice, the last day is [date]. Until then everything carries on as usual.",
            "We will hand over [what you will hand over] by that day, and send a final invoice for work done up to then."),
        Made("reference", "To whom it may concern", "To whom it may concern",
            "This letter confirms that [name] has worked with us since [date] as [role or service].",
            "In that time [what they did, and how they did it].",
            "Please contact me if you need to know more."),
        Made("thanks", "Thank you", "Thank you",
            "Thank you for [what you are thanking them for]. It meant a lot to us.",
            "We look forward to working with you again."),
    ];

    private static LetterTemplate Made(string id, string name, string subject, params string[] paragraphs)
    {
        var body = new System.Text.StringBuilder();
        void Say(string words) => body.Append("<p>").Append(words.Length == 0 ? "<br>" : WebUtility.HtmlEncode(words)).Append("</p>");
        Say(id == "reference" ? "To whom it may concern," : "Dear {name},");
        Say("");
        var listing = false;
        foreach (var words in paragraphs.Length == 0 ? [""] : paragraphs)
        {
            var point = words.StartsWith("- ", StringComparison.Ordinal);
            if (point != listing)
                body.Append(point ? "<ul>" : "</ul><p><br></p>");
            listing = point;
            if (point)
            {
                body.Append("<li>").Append(WebUtility.HtmlEncode(words[2..])).Append("</li>");
                continue;
            }
            Say(words);
            Say("");
        }
        if (listing)
            body.Append("</ul>");
        Say("Kind regards,");
        // Room to sign by hand.
        Say("");
        Say("");
        Say("{me}");
        Say("{business}");
        return new LetterTemplate(id, name, subject, body.ToString());
    }

    /// <summary>The template's words with the names in them. With nobody to greet it says Sir or Madam; a line for a name that isn't known goes.</summary>
    public static RichDocument Fill(string html, LetterNames names)
    {
        var filled = Put(html, "{name}", First(names.Name) ?? "Sir or Madam");
        filled = Put(filled, "{client}", names.Client ?? "you");
        filled = Put(filled, "{me}", names.Me ?? "");
        filled = Put(filled, "{business}", names.Business ?? "");
        return RichHtml.Read(filled, RichHtml.DataAddress);
    }

    /// <summary>A letter's words as a template: the person greeted and the client's name go back to being fields.</summary>
    public static string AsTemplate(RichDocument body, LetterNames names)
    {
        var html = RichHtml.Write(body, RichHtml.ToDataAddress);
        if (names.Client?.Trim() is { Length: > 0 } client)
            html = html.Replace(WebUtility.HtmlEncode(client), "{client}", StringComparison.Ordinal);
        if (First(names.Name) is { } first)
            html = html.Replace("Dear " + WebUtility.HtmlEncode(first), "Dear {name}", StringComparison.Ordinal);
        return html;
    }

    private static string Put(string html, string field, string words) =>
        html.Replace(field, WebUtility.HtmlEncode(words.Trim()), StringComparison.OrdinalIgnoreCase);

    private static string? First(string? name) =>
        (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim(',', '"', '\'') is { Length: > 0 } first && !first.Contains('@') ? first : null;

    /// <summary>The name and address for the top of a letter to this client: the business, who it is for the attention of, then the address.</summary>
    public static string AddressOf(Client client)
    {
        var lines = new List<string> { client.Called.Trim() };
        var person = client.ContactPerson?.Trim() is { Length: > 0 } contact ? contact : client.Called == client.Name ? null : client.Name.Trim();
        if (person is not null && !string.Equals(person, lines[0], StringComparison.OrdinalIgnoreCase))
            lines.Add("Attention: " + person);
        lines.AddRange((client.Address ?? "").ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        return string.Join("\n", lines);
    }

    /// <summary>Who a letter to this client greets: the contact person, or the name when that is a person and not the business.</summary>
    public static string? Greets(Client client) =>
        client.ContactPerson?.Trim() is { Length: > 0 } contact ? contact : client.Called == client.Name ? null : client.Name;

    /// <summary>What is still in [square brackets], each once, in the order it comes.</summary>
    public static IReadOnlyList<string> Gaps(string subject, RichDocument body) =>
        [.. Gap().Matches(subject + "\n" + RichText.ToText(body)).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>"Still to fill in: [date] and [new price]", or "" when nothing is.</summary>
    public static string GapsText(IReadOnlyList<string> gaps) => gaps.Count switch
    {
        0 => "",
        1 => "Still to fill in: " + gaps[0],
        <= 3 => "Still to fill in: " + string.Join(", ", gaps.Take(gaps.Count - 1)) + " and " + gaps[^1],
        _ => $"Still to fill in: {gaps[0]}, {gaps[1]} and {gaps.Count - 2} more",
    };

    /// <summary>The words of the mail a letter goes with.</summary>
    public static string MailWords(Letter letter, string? greets)
    {
        var first = First(greets);
        var about = letter.Subject.Trim() is { Length: > 0 } subject ? $" about \"{subject}\"" : "";
        return $"Hi{(first is null ? "" : " " + first)},\n\nPlease find our letter{about} attached.";
    }

    /// <summary>The PDF's name: "2027-01-02 Price change - Karoo Lodge.pdf".</summary>
    public static string FileName(Letter letter)
    {
        var who = FirstLine(letter.To);
        var name = letter.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + Subject(letter) + (who.Length > 0 ? " - " + who : "");
        var safe = string.Concat(name.Select(c => char.IsControl(c) || "<>:\"/\\|?*[]".Contains(c, StringComparison.Ordinal) ? ' ' : c));
        safe = Spaces().Replace(safe, " ").Trim(' ', '.');
        return (safe.Length > 120 ? safe[..120].TrimEnd(' ', '.') : safe) + ".pdf";
    }

    public static string Subject(Letter letter) => letter.Subject.Trim() is { Length: > 0 } subject ? subject : "Letter";

    public static string FirstLine(string text) => text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";

    public static string Day(DateOnly date) => date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>The letters with every one of these words in who they are to, the subject or the reference, newest first.</summary>
    public static IReadOnlyList<Letter> Find(IEnumerable<Letter> letters, string search)
    {
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return [.. letters.Where(l => words.All(w => $"{l.To}\n{l.Subject}\n{l.Reference}".Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .OrderByDescending(l => l.Changed)];
    }

    [GeneratedRegex(@"\[[^\[\]\r\n]{2,60}\]")]
    private static partial Regex Gap();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
