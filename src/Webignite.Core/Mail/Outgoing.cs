using System.Globalization;
using System.Net;
using System.Text;

namespace Webignite.Core.Mail;

/// <summary>
/// A file going out with a mail. It is either a file on this PC, or an attachment carried over from
/// the message being forwarded or the draft being finished (by its position in that message).
/// </summary>
public sealed record OutgoingAttachment(string FileName, long Size, string? FilePath = null, int? SourceIndex = null);

/// <summary>Mail being written. Sending only ever happens when Eddie presses Send.</summary>
public sealed record OutgoingMail
{
    public required string AccountId { get; init; }
    public IReadOnlyList<MailPerson> To { get; init; } = [];
    public IReadOnlyList<MailPerson> Cc { get; init; } = [];
    public IReadOnlyList<MailPerson> Bcc { get; init; } = [];

    /// <summary>Where replies should go, when not to the sender.</summary>
    public IReadOnlyList<MailPerson> ReplyTo { get; init; } = [];

    public string Subject { get; init; } = "";

    /// <summary>
    /// Set by a step run just before sending that already told Xero the mail went (a quote marked sent), so a send
    /// that then fails says so. Never stored.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ToldXeroSent { get; init; }

    /// <summary>
    /// What was typed, signature included, as plain text. Without <see cref="Html"/> it may carry the light
    /// marks (**bold**) and the HTML version is made from it.
    /// </summary>
    public string Body { get; init; } = "";

    /// <summary>The editor's HTML for what was typed, signature included, when written in the mail editor.</summary>
    public string? Html { get; init; }

    /// <summary>Pictures in <see cref="Html"/>, by the cid: they are referred to with.</summary>
    public IReadOnlyList<InlineImage> Images { get; init; } = [];

    /// <summary>The message being replied to or forwarded, shown under the new text.</summary>
    public Quoted? Quote { get; init; }

    public string? InReplyTo { get; init; }
    public IReadOnlyList<string> References { get; init; } = [];
    public IReadOnlyList<OutgoingAttachment> Attachments { get; init; } = [];

    /// <summary>The draft on the server this replaces, so saving or sending doesn't leave an old copy behind.</summary>
    public uint? DraftUid { get; init; }

    /// <summary>A designed frame put around the words as the mail goes (quotes and invoices); null for plain mail.</summary>
    public MailLayout? Layout { get; init; }

    /// <summary>The calendar part of an answer to an invite (<see cref="Calendar.InviteReply"/>), which the organiser's calendar reads; null for other mail.</summary>
    public string? CalendarAnswer { get; init; }

    /// <summary>Claude or ChatGPT, when one of them drafted it. Kept on the draft as it is saved; never on the mail that goes.</summary>
    public string? DraftedBy { get; init; }
}

/// <summary>A picture inside the mail's text, sent as part of the message.</summary>
public sealed record InlineImage(string ContentId, byte[] Data, string ContentType);

/// <summary>The earlier message shown under a reply or forward.</summary>
public sealed record Quoted(string Header, string Text, string? Html, bool IsForward);

public static class Recipients
{
    /// <summary>Who a mail goes to, short: "Thandi Mokoena", "Thandi Mokoena and Pieter" or "Thandi Mokoena and 2 others".</summary>
    public static string Short(IReadOnlyList<MailPerson> people) => people.Count switch
    {
        0 => "nobody",
        1 => people[0].Display,
        2 => $"{people[0].Display} and {people[1].Display}",
        _ => $"{people[0].Display} and {people.Count - 1} others",
    };

    /// <summary>
    /// Who a client's mail goes to: each address on them, as some have more than one. The contact's name goes on the
    /// address only when there is one, as it says nothing of whose the others are.
    /// </summary>
    public static IReadOnlyList<MailPerson> Of(Clients.Client client)
    {
        var people = Parse(client.Email).People;
        return people is [{ Name: null } only] ? [only with { Name = client.ContactPerson ?? client.Name }] : people;
    }

    /// <summary>
    /// Reads what was typed in a To, Cc or Bcc box: addresses split by commas or semicolons, with or
    /// without a name, e.g. "Thandi Mokoena &lt;thandi@karoocoffee.co.za&gt;, pieter@bosveld.co.za".
    /// Anything that isn't an address comes back in Bad, as typed.
    /// </summary>
    public static (IReadOnlyList<MailPerson> People, IReadOnlyList<string> Bad) Parse(string? text)
    {
        var people = new List<MailPerson>();
        var bad = new List<string>();
        foreach (var part in Split(text ?? ""))
        {
            var item = part.Trim();
            if (item.Length == 0)
                continue;
            string? name = null;
            var address = item;
            var open = item.LastIndexOf('<');
            if (open >= 0 && item.EndsWith('>'))
            {
                name = item[..open].Trim().Trim('"').Trim();
                address = item[(open + 1)..^1].Trim();
            }
            if (Addresses.LooksValid(address))
            {
                if (!people.Any(p => p.Address.Equals(address, StringComparison.OrdinalIgnoreCase)))
                    people.Add(new MailPerson(string.IsNullOrWhiteSpace(name) ? null : name, address));
            }
            else
                bad.Add(item);
        }
        return (people, bad);
    }

    public static string Format(IEnumerable<MailPerson> people) => string.Join(", ", people.Select(p => p.ToString()));

    /// <summary>
    /// What an address box says, as the people in it: the same for "Lucy &lt;lucy@x.co.za&gt;" and the box's own
    /// "Lucy &lt;lucy@x.co.za&gt;, " with a place to type the next one, so showing a mail doesn't count as changing it.
    /// </summary>
    public static string Key(string? text)
    {
        var (people, bad) = Parse(text);
        return Format(people) + (bad.Count > 0 ? " | " + string.Join(", ", bad) : "");
    }

    // Splits on commas and semicolons, except inside quotes or angle brackets ("Mokoena, Thandi" <t@k.co.za>).
    /// <summary>
    /// An address box as chips, as Gmail shows them: every address followed by a comma or semicolon is done (a
    /// chip), and what follows the last one is still being typed.
    /// </summary>
    public static (IReadOnlyList<string> Done, string Typing) Chips(string? text)
    {
        var parts = Split(text ?? "").ToList();
        var done = parts.Take(parts.Count - 1).Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        return (done, parts[^1].TrimStart());
    }

    /// <summary>The box's text from its chips and what's being typed: "a, b, typing".</summary>
    public static string Join(IEnumerable<string> done, string typing)
    {
        var list = done.ToList();
        return list.Count == 0 ? typing : string.Join(", ", list) + ", " + typing;
    }

    /// <summary>
    /// What a chip says: the person's name, typed with the address or known from Contacts, clients or mail they've
    /// sent; otherwise the address. And whether it's a real address.
    /// </summary>
    public static (string Label, bool Valid) Chip(string entry, IReadOnlyDictionary<string, string>? names = null)
    {
        var (people, _) = Parse(entry);
        if (people is not [var person])
            return (entry.Trim(), false);
        if (person.Name is { Length: > 0 } name)
            return (name, true);
        return (names is not null && names.TryGetValue(person.Address, out var known) ? known : person.Address, true);
    }

    private static IEnumerable<string> Split(string text)
    {
        var current = new StringBuilder();
        var quoted = false;
        var angled = false;
        foreach (var c in text)
        {
            if (c == '"') quoted = !quoted;
            else if (c == '<') angled = true;
            else if (c == '>') angled = false;
            if ((c == ',' || c == ';' || c == '\n') && !quoted && !angled)
            {
                yield return current.ToString();
                current.Clear();
            }
            else
                current.Append(c);
        }
        yield return current.ToString();
    }
}

public static class Replies
{
    /// <summary>
    /// Who a reply goes to. A reply goes to the Reply-To address if the sender set one, otherwise the
    /// sender. Reply all adds everyone else on the mail, leaving out your own mailboxes.
    /// </summary>
    public static (IReadOnlyList<MailPerson> To, IReadOnlyList<MailPerson> Cc) Recipients(
        MailPerson? from, IReadOnlyList<MailPerson> replyTo, IReadOnlyList<MailPerson> to, IReadOnlyList<MailPerson> cc,
        IReadOnlyCollection<string> myAddresses, bool all)
    {
        bool Mine(MailPerson p) => myAddresses.Contains(p.Address, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<MailPerson> Keep(IEnumerable<MailPerson> people) => people.Where(p => !Mine(p) && seen.Add(p.Address)).ToList();

        var main = replyTo.Count > 0 ? replyTo : from is null ? [] : [from];
        // Replying to your own sent mail goes back to the people you wrote to.
        if (main.All(Mine))
            main = to;
        var first = Keep(main);
        if (!all)
            return (first, []);
        var others = Keep(to.Concat(cc));
        return (first, others);
    }

    public static string Header(MailPerson? from, DateTimeOffset date) =>
        $"On {date.ToLocalTime().ToString("dddd, d MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture)}, {from?.Display ?? "someone"} wrote:";

    public static string ForwardHeader(MailPerson? from, IReadOnlyList<MailPerson> to, DateTimeOffset date, string subject) =>
        "---------- Forwarded message ----------\n"
        + $"From: {from}\n"
        + $"Date: {date.ToLocalTime().ToString("dddd, d MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture)}\n"
        + $"Subject: {subject}\n"
        + $"To: {string.Join(", ", to.Select(p => p.ToString()))}";

    /// <summary>The thread a reply belongs to: the original's references plus the original itself.</summary>
    public static IReadOnlyList<string> References(IEnumerable<string> originalReferences, string? originalId) =>
        originalReferences.Concat(originalId is null ? [] : [originalId]).Distinct().TakeLast(20).ToList();

    /// <summary>What a new mail starts with: blank lines to type in, then the signature.</summary>
    public static string StartBody(string? signature) =>
        string.IsNullOrWhiteSpace(signature) ? "" : "\n\n" + signature.TrimEnd();

    /// <summary>The plain-text version of a mail: the new text, then the earlier message quoted.</summary>
    public static string TextPart(OutgoingMail mail)
    {
        var body = mail.Html is null ? MailFormat.ToText(mail.Body.TrimEnd()) : mail.Body.TrimEnd();
        if (mail.Layout is { TextAfter.Length: > 0 } layout)
            body += "\n\n" + layout.TextAfter.TrimEnd();
        if (mail.Quote is not { } quote)
            return body;
        var earlier = quote.IsForward
            ? quote.Text.TrimEnd()
            : string.Join('\n', quote.Text.TrimEnd().Replace("\r", "").Split('\n').Select(l => l.Length == 0 ? ">" : "> " + l));
        return body + "\n\n" + quote.Header + "\n" + earlier + "\n";
    }

    /// <summary>Marks the typed part of the HTML, so a reopened draft gets back exactly what was written.</summary>
    public const string BodyClass = "webignite-body";

    /// <summary>
    /// Marks the typed part of a reply or forward written as plain words (on the phone, from a notification, by an
    /// assistant), signature picture included, so a draft opened again finds where the earlier mail starts and quotes it
    /// laid out as it was. Unlike <see cref="BodyClass"/> it says nothing about the words themselves: those are read
    /// back from the mail's text.
    /// </summary>
    public const string TypedClass = "webignite-typed";

    /// <summary>How the quoted mail starts in a reply's HTML, so a reopened draft finds it again.</summary>
    public const string QuoteOpen = "<blockquote style=\"margin:0 0 0 .8ex; border-left:1px solid #ccc; padding-left:1ex\">";

    /// <summary>The HTML version: the new text, then the earlier message in a quote block.</summary>
    public static string HtmlPart(OutgoingMail mail, string? signatureImageId = null)
    {
        // Inside a layout, the words take the layout's own type; plain mail sets its own.
        var html = new StringBuilder(mail.Layout is null ? "<div style=\"font-family: Arial, sans-serif; font-size: 10.5pt\">" : "<div>");
        // Words typed plainly above an earlier mail are marked too, or the draft opened again couldn't tell where that
        // mail starts and quoted it as plain text, its layout and pictures gone.
        var marksTyped = mail.Html is null && mail.Quote is not null;
        if (mail.Html is not null)
            html.Append("<div class=\"").Append(BodyClass).Append("\">").Append(mail.Html).Append("</div>");
        else
            html.Append(marksTyped ? "<div class=\"" + TypedClass + "\">" : "").Append(MailFormat.ToHtml(mail.Body.TrimEnd()));
        if (signatureImageId is not null)
            html.Append("<p><img src=\"cid:").Append(signatureImageId).Append("\" alt=\"\" style=\"max-width:400px\"></p>");
        if (marksTyped)
            html.Append("</div>");
        if (mail.Quote is { } quote)
        {
            html.Append("<br><div>").Append(WebUtility.HtmlEncode(quote.Header).Replace("\n", "<br>")).Append("</div>");
            html.Append(quote.IsForward ? "<div>" : QuoteOpen);
            html.Append(quote.Html ?? MailHtml.FromText(quote.Text));
            html.Append(quote.IsForward ? "</div>" : "</blockquote>");
        }
        html.Append("</div>");
        return mail.Layout is { } layout ? layout.Html.Replace(MailLayout.BodyMarker, html.ToString(), StringComparison.Ordinal) : html.ToString();
    }
}

public static class OutgoingRules
{
    /// <summary>xneelo and most providers refuse mail much over 25 MB, and attachments grow by a third when sent.</summary>
    public const long MaxAttachmentBytes = 18 * 1024 * 1024;

    /// <summary>Problems that stop a mail being sent. Drafts can be saved with none of this filled in.</summary>
    public static IReadOnlyList<string> CheckForSending(OutgoingMail mail, IReadOnlyList<string> badAddresses)
    {
        var problems = new List<string>();
        if (badAddresses.Count > 0)
            problems.Add($"These don't look like email addresses: {string.Join(", ", badAddresses)}");
        if (mail.To.Count + mail.Cc.Count + mail.Bcc.Count == 0)
            problems.Add("Add at least one person to send it to.");
        if (mail.Attachments.Sum(a => a.Size) + mail.Images.Sum(i => i.Data.LongLength) > MaxAttachmentBytes)
            problems.Add(mail.Images.Count == 0
                ? "The attachments are too big to email together (18 MB at most). Send fewer, or share a link instead."
                : "The attachments and the pictures in the mail are too big to email together (18 MB at most). Take some out, or share a link instead.");
        return problems;
    }

    private static readonly string[] AttachmentWords = ["attached", "attachment", "see attach", "find attach", "enclosed"];

    /// <summary>A gentle check before sending, like Thunderbird's: mail that mentions an attachment but has none.</summary>
    public static bool MentionsMissingAttachment(OutgoingMail mail)
    {
        if (mail.Attachments.Count > 0)
            return false;
        var text = mail.Body.ToLowerInvariant();
        return AttachmentWords.Any(text.Contains);
    }
}
