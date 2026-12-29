namespace Webignite.Core.Documents;

/// <summary>
/// A quote or invoice made final with no signal: it needs its number from the sync server, so it waits, and the PC
/// that started it numbers it (and mails it, when asked) by itself once the server can be reached.
/// </summary>
public sealed record SignalWait
{
    /// <summary>When Approve and email (or Make final) was clicked.</summary>
    public DateTimeOffset Since { get; init; }

    /// <summary>The PC that clicked it: only that one numbers and mails it, so a second PC never sends it again.</summary>
    public required string By { get; init; }

    /// <summary>Mail it once it has its number, to <see cref="To"/>.</summary>
    public bool Email { get; init; }

    /// <summary>Who the mail goes to, as typed or found when it was clicked.</summary>
    public string? To { get; init; }

    /// <summary>Who gets a copy: the others at the client who get this kind of mail.</summary>
    public string? Cc { get; init; }

    /// <summary>The last time it was tried and the server still couldn't be reached.</summary>
    public DateTimeOffset? Tried { get; init; }
}

/// <summary>The rules for quotes and invoices waiting for signal (<see cref="SignalWait"/>).</summary>
public static class WaitingForSignal
{
    public const string Label = "Waiting for signal";

    public static bool IsWaiting(StoredDocument s) => s.Waiting is not null && CanWait(s);

    // Not final yet: a draft, or one Claude or ChatGPT prepared, which is made final the same way (OwnInvoicing.CanIssue).
    private static bool CanWait(StoredDocument s) => s.Status is DocumentStatus.Draft or DocumentStatus.AwaitingApproval;

    /// <summary>Those this PC must number and send once there's signal, oldest first.</summary>
    public static IReadOnlyList<StoredDocument> MineToSend(IEnumerable<StoredDocument> all, string device) =>
        all.Where(s => IsWaiting(s) && string.Equals(s.Waiting!.By, device, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.Waiting!.Since).ToList();

    /// <summary>
    /// Those this PC numbered and was about to mail when Ignis closed: final, their mail not known to have gone. They are
    /// never mailed again by themselves, as the mail may have gone just before; the person is told instead.
    /// </summary>
    public static IReadOnlyList<StoredDocument> CutShort(IEnumerable<StoredDocument> all, string device) =>
        [.. all.Where(s => s is { Status: DocumentStatus.Issued, Waiting: { Email: true } wait } && string.Equals(wait.By, device, StringComparison.OrdinalIgnoreCase))];

    /// <summary>What the note says about one of <see cref="CutShort"/>.</summary>
    public const string CutShortWhy = "Ignis closed before its mail was sent. Check Sent before emailing it.";

    /// <summary>Sets it waiting. Null when it isn't a draft any more (made final or sent meanwhile).</summary>
    public static StoredDocument? Start(StoredDocument s, string device, bool email, string? to, DateTimeOffset now, string? cc = null) =>
        !CanWait(s) ? null
        : s with
        {
            Waiting = new SignalWait { Since = now, By = device, Email = email, To = Trimmed(to), Cc = Trimmed(to) is null ? null : Trimmed(cc) },
            Updated = now,
        };

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>Stops waiting and puts it back to a draft that can be changed. Null when it wasn't waiting.</summary>
    public static StoredDocument? Stop(StoredDocument s, DateTimeOffset now) =>
        s.Waiting is null ? null : s with { Waiting = null, Updated = now };

    /// <summary>Notes that it was tried and there's still no signal.</summary>
    public static StoredDocument? Tried(StoredDocument s, DateTimeOffset now) =>
        s.Waiting is null ? null : s with { Waiting = s.Waiting with { Tried = now } };

    /// <summary>Whether it's time to try again: every minute for the first hour, then every five.</summary>
    public static bool Due(SignalWait wait, DateTimeOffset now) =>
        wait.Tried is not { } tried || now - tried >= (now - wait.Since < TimeSpan.FromHours(1) ? TimeSpan.FromSeconds(55) : TimeSpan.FromMinutes(5));

    /// <summary>What the editor says while it waits.</summary>
    public static string Line(StoredDocument s, string device, DateTimeOffset now)
    {
        var wait = s.Waiting!;
        var kind = s.Document.Kind == DocumentKind.Quote ? "quote" : "invoice";
        var since = Since(wait.Since, now);
        if (!string.Equals(wait.By, device, StringComparison.OrdinalIgnoreCase))
            return $"{Label} on {wait.By} since {since}. That PC numbers it{(wait.Email ? " and emails it" : "")} once it can reach the sync server.";
        return wait.Email && wait.To is { } to
            ? $"{Label} since {since}. As soon as Ignis can reach the sync server, this {kind} gets its number and is emailed to {to}. Ignis needs to be open."
            : $"{Label} since {since}. As soon as Ignis can reach the sync server, this {kind} gets its number and is made final. Ignis needs to be open.";
    }

    /// <summary>What's said when it starts waiting.</summary>
    public static string Started(StoredDocument s, bool email, string? to)
    {
        var kind = s.Document.Kind == DocumentKind.Quote ? "quote" : "invoice";
        return email && to is { Length: > 0 }
            ? $"No signal, so the {kind} is waiting. It gets its number and goes to {to} by itself once Ignis can reach the sync server."
            : $"No signal, so the {kind} is waiting. It gets its number by itself once Ignis can reach the sync server.";
    }

    /// <summary>The note once it went: "Q-0042 went to Thandi Mokoena".</summary>
    public static (string Title, string Text) Went(string number, string to, DateTimeOffset since, DateTimeOffset now) =>
        ($"{number} went to {to}", $"It waited for signal from {Since(since, now)}, then got its number and was emailed.");

    /// <summary>The note once it's made final without a mail.</summary>
    public static (string Title, string Text) MadeFinal(string number, string? why) =>
        ($"{number} is made final", why is null ? "It got its number once there was signal. Click here to open it." : $"It got its number, but {why} Click here to open it and email it.");

    private static string Since(DateTimeOffset since, DateTimeOffset now) =>
        since.Date == now.Date ? since.ToString("HH:mm", System.Globalization.CultureInfo.CurrentCulture)
        : since.ToString("d MMM, HH:mm", System.Globalization.CultureInfo.CurrentCulture);
}
