using System.Text.Json;
using System.Text.Json.Serialization;
using Webignite.Core.Phone;

namespace Webignite.Core.Mail;

/// <summary>A mailbox as it goes from the PC to the phone: its settings and password.</summary>
public sealed record MailboxHandover(MailAccount Account, string Password);

/// <summary>A mailbox put in a QR code for the phone, and the code that unlocks it.</summary>
public sealed record MailboxCode(string Payload, string Code, DateTimeOffset Expires);

/// <summary>
/// Puts a mailbox on the phone without sending it over the internet. The PC shows a QR code holding the mailbox's
/// settings and password, locked with an 8-letter code it shows beside it (<see cref="QrLock"/>); the phone scans
/// the QR and the person types the code. A photo of the QR alone opens nothing, and the QR stops working after
/// <see cref="Lasts"/>. The signature picture stays behind, as a
/// QR can't hold it, and a long signature is left off too.
/// </summary>
public static class MailboxTransfer
{
    public const string Prefix = "IGNIS-MAILBOX-1:";
    public static readonly TimeSpan Lasts = TimeSpan.FromMinutes(10);

    /// <summary>The most the locked part may hold, so the QR stays easy for a phone to read off a screen.</summary>
    private const int MostBytes = 1200;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed record Sealed(
        string DisplayName, string Address, string ImapHost, int ImapPort, string SmtpHost, int SmtpPort,
        string? UserName, string? Signature, string Password, DateTimeOffset Expires, string? SmtpUserName = null, string? SignInWith = null);

    public static MailboxCode Make(MailAccount account, string password, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(account);
        var expires = now + Lasts;
        var inside = new Sealed(account.DisplayName, account.Address, account.ImapHost, account.ImapPort,
            account.SmtpHost, account.SmtpPort, account.UserName, account.Signature, password, expires, account.SmtpUserName, account.SignInWith);
        var plain = JsonSerializer.SerializeToUtf8Bytes(inside, Json);
        if (plain.Length > MostBytes)
            plain = JsonSerializer.SerializeToUtf8Bytes(inside with { Signature = null }, Json);
        if (plain.Length > MostBytes)
            throw new InvalidOperationException("This mailbox's details are too long to fit in a code.");
        var (payload, code) = QrLock.Lock(Prefix, plain);
        return new MailboxCode(payload, code, expires);
    }

    /// <summary>Whether scanned text is one of these codes at all, so the phone can say so when it isn't.</summary>
    public static bool IsMailboxCode(string? scanned) => QrLock.Is(Prefix, scanned);

    /// <summary>Tidies what the person typed: capitals, with spaces, dashes and anything else left out.</summary>
    public static string Tidy(string typed) => QrLock.Tidy(typed);

    /// <summary>Opens a scanned code with the typed letters; the problem, said plainly, when it can't.</summary>
    public static (MailboxHandover? Mailbox, string? Problem) Open(string scanned, string typed, DateTimeOffset now, Func<string> newId)
    {
        ArgumentNullException.ThrowIfNull(newId);
        var (plain, trouble) = QrLock.Open(Prefix, scanned, typed);
        if (Said(trouble, "That QR code isn't a mailbox from Ignis. On the PC, open Settings, Mail and pick Put on a phone.") is { } problem)
            return (null, problem);
        var inside = JsonSerializer.Deserialize<Sealed>(plain!, Json);
        if (inside is null)
            return (null, Unreadable);
        if (now > inside.Expires)
            return (null, "This QR code has run out. On the PC, pick Put on a phone again for a new one.");
        var account = new MailAccount
        {
            Id = newId(),
            DisplayName = inside.DisplayName,
            Address = inside.Address,
            ImapHost = inside.ImapHost,
            ImapPort = inside.ImapPort,
            SmtpHost = inside.SmtpHost,
            SmtpPort = inside.SmtpPort,
            UserName = inside.UserName,
            SmtpUserName = inside.SmtpUserName,
            SignInWith = inside.SignInWith,
            Signature = inside.Signature,
        };
        return (new MailboxHandover(account, inside.Password), null);
    }

    internal const string Unreadable = "The QR code didn't scan properly. Try again, holding the phone still.";

    /// <summary>What to tell the person when a QR wouldn't open; null when it did.</summary>
    internal static string? Said(QrLock.Trouble trouble, string notOurs) => trouble switch
    {
        QrLock.Trouble.None => null,
        QrLock.Trouble.NotOurs => notOurs,
        QrLock.Trouble.CodeLength => $"The code is {QrLock.CodeLength} letters and numbers, as the PC shows it.",
        QrLock.Trouble.WrongCode => "That code doesn't fit this QR code. Check it against the PC.",
        _ => Unreadable,
    };
}
