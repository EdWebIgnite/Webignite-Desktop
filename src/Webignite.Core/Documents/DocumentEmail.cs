using System.Text.RegularExpressions;

namespace Webignite.Core.Documents;

/// <summary>The subject and text of the email that goes with an invoice or quote, with Xero-style [placeholders].</summary>
public sealed record EmailTemplate(string Subject, string Body);

/// <summary>The templates pasted from Xero, kept in Settings.</summary>
public sealed record EmailTemplates
{
    public EmailTemplate Invoice { get; init; } = new(
        "Invoice [Invoice Number] from [Trading Name] for [Contact Name]",
        """
        Hi [Contact First Name],

        Here's invoice [Invoice Number] for [Currency Code] [Invoice Total].

        The amount outstanding of [Currency Code] [Amount Due] is due on [Due Date].

        View and pay your bill online: [Online Invoice Link]

        If you have any questions, please let us know.

        Thanks,
        [Trading Name]
        """);

    public EmailTemplate Quote { get; init; } = new(
        "Quote [Quote Number] from [Trading Name] for [Contact Name]",
        """
        Hi [Contact First Name],

        Thank you for your enquiry.

        Here's quote [Quote Number] for [Currency Code] [Quote Total].

        If you have any questions, please let us know.

        Thanks,
        [Trading Name]
        """);

    public EmailTemplate FollowUp { get; init; } = new(
        "Following up: quote [Quote Number] from [Trading Name]",
        """
        Hi [Contact First Name],

        I'm following up on quote [Quote Number] for [Quote Total]. Do you have any questions, or would you like to go ahead?

        The quote is valid until [Expiry Date].

        Thanks,
        [Trading Name]
        """);

    public EmailTemplate Reminder { get; init; } = new(
        "Reminder: invoice [Invoice Number] is overdue",
        """
        Hi [Contact First Name],

        A friendly reminder that invoice [Invoice Number] for [Amount Due] was due on [Due Date], and is now [Days Overdue] overdue.

        You can view and pay it online: [Online Invoice Link]

        If you've already paid, please ignore this mail, and thank you.

        Thanks,
        [Trading Name]
        """);

    public EmailTemplate Statement { get; init; } = new(
        "Statement from [Trading Name] for [Contact Name]",
        """
        Hi [Contact First Name],

        Here's your statement as at [Statement Date]. [Amount Due] is outstanding:

        [Statement Lines]

        If you've already paid, thank you, and please ignore this.

        Thanks,
        [Trading Name]
        """);

    public EmailTemplate For(DocumentKind kind) => kind == DocumentKind.Quote ? Quote : Invoice;

    /// <summary>The follow-up for a quote, or the reminder for an invoice.</summary>
    public EmailTemplate ChaserFor(DocumentKind kind) => kind == DocumentKind.Quote ? FollowUp : Reminder;
}

/// <summary>What fills the placeholders, mostly read back from Xero so the email matches the PDF.</summary>
public sealed record DocumentEmailValues
{
    public required DocumentKind Kind { get; init; }
    public required string ContactName { get; init; }

    /// <summary>The contact person's first name in Xero. When Xero has none, the contact name is used.</summary>
    public string? FirstName { get; init; }
    public required string Number { get; init; }
    public required decimal Total { get; init; }
    public decimal? AmountDue { get; init; }

    /// <summary>The document's currency, so the mail shows the amounts as the PDF does. Null means the one in Settings.</summary>
    public string? Currency { get; init; }
    public DateOnly? DueOrExpiryDate { get; init; }
    public string? Reference { get; init; }
    public string? OnlineLink { get; init; }
    public required string TradingName { get; init; }

    /// <summary>For reminders: how many days past the due date (<see cref="DocumentEmail.DaysOverdue"/>).</summary>
    public int? DaysOverdue { get; init; }

    /// <summary>For statements: the unpaid invoices as text, and the date it's made.</summary>
    public string? StatementLines { get; init; }
    public DateOnly? StatementDate { get; init; }
}

/// <summary>What a mail about a quote or invoice made in Ignis itself says, on the PC and the phone alike.</summary>
public static class OwnDocumentEmail
{
    /// <param name="payLink">Where it can be paid online, as on its PDF (<see cref="DocumentSheet.PayLink"/>).</param>
    public static DocumentEmailValues Values(StoredDocument stored, Clients.Client? client, MailBrand brand, string? payLink) => new()
    {
        Currency = stored.Document.Currency,
        Kind = stored.Document.Kind,
        ContactName = client?.Called ?? stored.Document.Customer.Name,
        FirstName = string.IsNullOrWhiteSpace(client?.ContactPerson) ? null : client.ContactPerson.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0],
        Number = OwnInvoicing.NumberOf(stored) ?? "",
        Total = stored.Document.Total ?? 0,
        AmountDue = stored.Document.Kind == DocumentKind.Invoice ? OwnInvoicing.Due(stored) : null,
        DueOrExpiryDate = stored.Document.DueOrExpiryDate,
        Reference = stored.Document.Reference,
        OnlineLink = payLink,
        TradingName = string.IsNullOrWhiteSpace(brand.CompanyName) ? "Webignite" : brand.CompanyName.Trim(),
    };

    /// <summary>
    /// Who it goes to: the client's people for quotes or invoices (the contact person in To, the rest in Cc), else
    /// their first email, else the one on the document.
    /// </summary>
    public static (string? To, string? Cc) AddressFor(StoredDocument stored, Clients.Client? client, Func<string, Clients.Person?> person)
    {
        var (to, cc) = client is null ? (null, []) : Clients.ClientMailTo.Recipients(client, stored.Document.Kind == DocumentKind.Quote ? Clients.MailFor.Quotes : Clients.MailFor.Invoices, person);
        var address = to?.Email ?? Mail.ClientMail.First(client?.Email) ?? stored.Document.Customer.Email;
        return (string.IsNullOrWhiteSpace(address) ? null : address.Trim(), to is null || cc.Count == 0 ? null : string.Join(", ", cc.Select(p => p.Email)));
    }

    /// <summary>Where a quote's Accept this quote button replies: the email in the layout's footer, else the mailbox it goes from.</summary>
    public static string AcceptTo(MailBrand brand, string mailbox) =>
        brand.Email is { Length: > 0 } email && email.Contains('@', StringComparison.Ordinal) ? email.Trim() : mailbox;
}

/// <summary>A filled-in email, and any placeholder that couldn't be filled.</summary>
public sealed record FilledEmail(string Subject, string Body, IReadOnlyList<string> Unfilled)
{
    /// <summary>
    /// For a mail that goes by itself, with nobody to put it right: without the lines that still have a placeholder in
    /// them, such as the pay online line when there is no link. In the subject only the placeholder goes.
    /// </summary>
    public FilledEmail WithoutUnfilled()
    {
        if (Unfilled.Count == 0)
            return this;
        bool Has(string line) => Unfilled.Any(p => line.Contains(p, StringComparison.Ordinal));
        var lines = new List<string>();
        foreach (var line in Body.Split('\n').Where(l => !Has(l)))
            if (line.Trim().Length > 0 || lines.Count > 0 && lines[^1].Trim().Length > 0)
                lines.Add(line);
        var subject = Unfilled.Aggregate(Subject, (s, p) => s.Replace(p, "", StringComparison.Ordinal));
        return new FilledEmail(string.Join(' ', subject.Split(' ', StringSplitOptions.RemoveEmptyEntries)), string.Join('\n', lines).Trim(), []);
    }
}

public static partial class DocumentEmail
{
    /// <summary>How many days an invoice is past its due date, 0 when it isn't; null for a quote or without a date.</summary>
    public static int? DaysOverdue(DocumentKind kind, DateOnly? due, DateOnly today) =>
        kind == DocumentKind.Invoice && due is { } day ? Math.Max(0, today.DayNumber - day.DayNumber) : null;

    /// <summary>
    /// The placeholders offered for quote and invoice mail, as Xero names them. Replace also accepts a few more:
    /// [Organisation Name] (the same as [Trading Name]), [Online Quote Link], and [Statement Lines] and
    /// [Statement Date] for statement mail.
    /// </summary>
    public static IReadOnlyList<string> Placeholders(DocumentKind kind) => kind == DocumentKind.Quote
        ? ["[Contact Name]", "[Contact First Name]", "[Quote Number]", "[Quote Total]", "[Expiry Date]", "[Reference]", "[Trading Name]"]
        : ["[Contact Name]", "[Contact First Name]", "[Invoice Number]", "[Invoice Total]", "[Amount Due]", "[Due Date]", "[Reference]",
            "[Online Invoice Link]", "[Days Overdue]", "[Trading Name]"];

    public static FilledEmail Fill(EmailTemplate template, DocumentEmailValues values)
    {
        var unfilled = new List<string>();
        var subject = Replace(template.Subject, values, unfilled);
        var body = Replace(template.Body.Replace("\r", ""), values, unfilled);
        return new FilledEmail(subject.Trim(), body.Trim(), unfilled.Distinct().ToList());
    }

    /// <summary>
    /// Fills the mail for a document made final in Ignis. Its only online link is Payfast's, so without one the
    /// sentences that offer the link ("View and pay your bill online: ...") are left out rather than left unfilled.
    /// </summary>
    public static FilledEmail FillOwn(EmailTemplate template, DocumentEmailValues values) =>
        Fill(values.OnlineLink is null ? template with { Body = WithoutLink(template.Body) } : template, values);

    private static string WithoutLink(string body)
    {
        var lines = new List<string>();
        foreach (var line in body.Replace("\r", "").Split('\n'))
        {
            if (!OnlineLinkWords().IsMatch(line))
            {
                lines.Add(line);
                continue;
            }
            var rest = string.Join(" ", SentenceEnd().Split(line).Where(s => !OnlineLinkWords().IsMatch(s)));
            if (rest.Length > 0)
                lines.Add(rest);
            else if (lines.Count > 0 && lines[^1].Length == 0)
                lines.RemoveAt(lines.Count - 1); // its blank line goes with it
        }
        return string.Join("\n", lines);
    }

    [GeneratedRegex(@"\[Online (Invoice|Quote) Link\]", RegexOptions.IgnoreCase)]
    private static partial Regex OnlineLinkWords();

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceEnd();

    private static string Replace(string text, DocumentEmailValues v, List<string> unfilled)
    {
        // Rand amounts already carry "R", so Xero's [Currency Code] in front of an amount is dropped.
        text = CurrencyCode().Replace(text, "");
        return Placeholder().Replace(text, match =>
        {
            var name = match.Groups[1].Value.Trim().ToLowerInvariant();
            string? value = name switch
            {
                "contact name" => v.ContactName,
                "contact first name" => string.IsNullOrWhiteSpace(v.FirstName) ? v.ContactName : v.FirstName.Trim(),
                "invoice number" or "quote number" or "document number" => v.Number,
                "invoice total" or "quote total" or "total" => Money.Show(v.Total, v.Currency),
                "amount due" => Money.Show(v.AmountDue ?? v.Total, v.Currency),
                "due date" or "expiry date" => v.DueOrExpiryDate?.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
                "reference" => v.Reference ?? "",
                "online invoice link" or "online quote link" => v.OnlineLink,
                "trading name" or "organisation name" => v.TradingName,
                "statement lines" => v.StatementLines,
                "statement date" => v.StatementDate?.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
                "days overdue" => v.DaysOverdue is { } days ? (days == 1 ? "1 day" : $"{days} days") : null,
                _ => null,
            };
            if (value is null)
            {
                unfilled.Add(match.Value);
                return match.Value;
            }
            return value;
        });
    }

    [GeneratedRegex(@"\[([A-Za-z ]{2,40})\]")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\[Currency Code\]\s*", RegexOptions.IgnoreCase)]
    private static partial Regex CurrencyCode();
}
