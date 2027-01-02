using System.Globalization;
using Webignite.Core.Calendar;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Notes;

namespace Webignite.Core.Clients;

/// <summary>What the client timeline can keep to. Everything shows them all.</summary>
public enum ClientMomentKind { Everything, Mail, Quotes, Invoices, Meetings, Notes }

/// <summary>Something that happened with a client, or will: a mail, a quote, an invoice, a payment, a meeting or a note.</summary>
/// <param name="Opens">What a click opens: the mail, the quote or invoice, the diary entry or the note; null for a dated note, which shows whole.</param>
public sealed record ClientMoment(ClientMomentKind Kind, DateOnly Day, TimeOnly? At, string Title, string Detail, object? Opens = null, bool Late = false);

/// <summary>What the timeline is made from. The quotes, invoices, entries and notes are this client's only.</summary>
public sealed record ClientTimelineInput
{
    public required DateOnly Today { get; init; }

    /// <summary>The newest mail with them, both ways, at least as many as are to be shown.</summary>
    public IReadOnlyList<GlanceMail> Mail { get; init; } = [];

    public IReadOnlyList<StoredDocument> Documents { get; init; } = [];
    public IReadOnlyList<CalendarEvent> Events { get; init; } = [];
    public IReadOnlyList<Note> Notes { get; init; } = [];

    /// <summary>The dated notes kept on the client.</summary>
    public IReadOnlyList<ClientNote> Log { get; init; } = [];
}

/// <summary>A client's mail, quotes, invoices, payments, meetings and notes in one list by date, newest first.</summary>
public static class ClientTimeline
{
    public static string Label(ClientMomentKind kind) => kind.ToString();

    /// <summary>The newest moments of a kind, what is still to come first.</summary>
    public static IReadOnlyList<ClientMoment> Of(ClientTimelineInput input, ClientMomentKind kind, int most) =>
        [.. All(input).Where(m => kind == ClientMomentKind.Everything || m.Kind == kind)
            .OrderByDescending(m => m.Day).ThenByDescending(m => m.At ?? TimeOnly.MinValue).Take(most)];

    /// <summary>The heading a moment stands under: "Coming up", "This month" or the month by name.</summary>
    public static string Heading(DateOnly day, DateOnly today, CultureInfo culture) =>
        day > today ? "Coming up"
        : (day.Year, day.Month) == (today.Year, today.Month) ? "This month"
        : day.ToString("MMMM yyyy", culture);

    /// <summary>What to say when there is nothing of a kind.</summary>
    public static string Empty(ClientMomentKind kind) => kind switch
    {
        ClientMomentKind.Mail => "No mail with them on this PC.",
        ClientMomentKind.Quotes => "No quotes yet.",
        ClientMomentKind.Invoices => "No invoices yet.",
        ClientMomentKind.Meetings => "No meetings in the calendar.",
        ClientMomentKind.Notes => "No notes yet.",
        _ => "Nothing with them yet. Mail, quotes, invoices, meetings and notes show here by date.",
    };

    private static IEnumerable<ClientMoment> All(ClientTimelineInput input) =>
        input.Mail.Select(Of)
            .Concat(input.Documents.SelectMany(d => Of(d, input.Today)))
            // Time set aside for a task is work, not a meeting with them.
            .Concat(input.Events.Where(e => e.TaskId is null).Select(Of))
            .Concat(input.Notes.Where(n => n.Deleted is null).Select(Of))
            .Concat(input.Log.Select(n => new ClientMoment(ClientMomentKind.Notes, n.Date, null, n.Text.Trim(), "Note")));

    private static ClientMoment Of(GlanceMail mail)
    {
        var at = mail.Mail.Date.LocalDateTime;
        var who = mail.Outgoing ? "You to " + (mail.Mail.To.Count == 0 ? "them" : mail.Mail.To[0].Display) : mail.Mail.From?.Display ?? "";
        return new(ClientMomentKind.Mail, DateOnly.FromDateTime(at), TimeOnly.FromDateTime(at),
            string.IsNullOrWhiteSpace(mail.Mail.Subject) ? "(no subject)" : mail.Mail.Subject.Trim(), who, mail.Mail);
    }

    // A quote or invoice on its date, and each payment on its own day.
    private static IEnumerable<ClientMoment> Of(StoredDocument stored, DateOnly today)
    {
        var quote = stored.Document.Kind == DocumentKind.Quote;
        var kind = quote ? ClientMomentKind.Quotes : ClientMomentKind.Invoices;
        var number = OwnInvoicing.NumberOf(stored) is { Length: > 0 } n ? " " + n : "";
        var day = stored.Document.Date ?? Day(stored.Created);
        yield return new(kind, day, null, $"{(quote ? "Quote" : "Invoice")}{number}, {Money.Show(stored, stored.Document.Total ?? 0)}",
            Receivables.StatusText(stored, today), stored, Receivables.IsOverdue(stored, today));
        if (quote)
            yield break;
        var payments = stored.Own?.Payments ?? [];
        foreach (var paid in payments)
            yield return new(kind, paid.Date, null, $"{Money.Show(stored, paid.Amount)} {(paid.FromCredit ? "taken from their credit" : "paid")}",
                $"For invoice{number}", stored);
        // Paid in Xero, which says only the last day and how much in all.
        if (payments.Count == 0 && stored.Xero.PaidOn is { } on && (stored.Xero.AmountPaid ?? stored.Document.Total) is > 0 and var amount)
            yield return new(kind, on, null, $"{Money.Show(stored, amount)} paid", $"For invoice{number}", stored);
    }

    private static ClientMoment Of(CalendarEvent ev) =>
        new(ClientMomentKind.Meetings, ev.Date, ev.Start, ev.Title, string.IsNullOrWhiteSpace(ev.Location) ? "Calendar" : ev.Location.Trim(), ev);

    private static ClientMoment Of(Note note)
    {
        var at = note.Created.LocalDateTime;
        return new(ClientMomentKind.Notes, DateOnly.FromDateTime(at), TimeOnly.FromDateTime(at), NoteRules.Name(note), "Note in Notes", note);
    }

    private static DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(at.LocalDateTime);
}
