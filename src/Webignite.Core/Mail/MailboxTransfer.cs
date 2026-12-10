using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Webignite.Core.Mail;

/// <summary>A mailbox as it goes from the PC to the phone: its settings and password.</summary>
public sealed record MailboxHandover(MailAccount Account, string Password);

/// <summary>A mailbox put in a QR code for the phone, and the code that unlocks it.</summary>
public sealed record MailboxCode(string Payload, string Code, DateTimeOffset Expires);

/// <summary>
/// Puts a mailbox on the phone without sending it over the internet. The PC shows a QR code holding the mailbox's
/// settings and password, locked with an 8-letter code it shows beside it; the phone scans the QR and the person
/// types the code. A photo of the QR alone opens nothing: the lock is AES-GCM with a key stretched from the code
/// (PBKDF2, SHA-256), and the QR stops working after <see cref="Lasts"/>. The signature picture stays behind, as a
/// QR can't hold it, and a long signature is left off too.
/// </summary>
public static class MailboxTransfer
{
    public const string Prefix = "IGNIS-MAILBOX-1:";
    public static readonly TimeSpan Lasts = TimeSpan.FromMinutes(10);

    /// <summary>Letters and digits that can't be mistaken for each other (no 0, O, 1, I or L).</summary>
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    private const int CodeLength = 8;
    private const int Iterations = 210_000;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    /// <summary>The most the locked part may hold, so the QR stays easy for a phone to read off a screen.</summary>
    private const int MostBytes = 1200;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed record Sealed(
        string DisplayName, string Address, string ImapHost, int ImapPort, string SmtpHost, int SmtpPort,
        string? UserName, string? Signature, string Password, DateTimeOffset Expires);

    public static MailboxCode Make(MailAccount account, string password, DateTimeOffset now)
    {
        var expires = now + Lasts;
        var code = NewCode();
        var inside = new Sealed(account.DisplayName, account.Address, account.ImapHost, account.ImapPort,
            account.SmtpHost, account.SmtpPort, account.UserName, account.Signature, password, expires);
        var plain = JsonSerializer.SerializeToUtf8Bytes(inside, Json);
        if (plain.Length > MostBytes)
            plain = JsonSerializer.SerializeToUtf8Bytes(inside with { Signature = null }, Json);
        if (plain.Length > MostBytes)
            throw new InvalidOperationException("This mailbox's details are too long to fit in a code.");

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var sealedBytes = new byte[plain.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(Key(code, salt), TagSize))
            aes.Encrypt(nonce, plain, sealedBytes, tag, Encoding.ASCII.GetBytes(Prefix));
        var payload = Prefix + Convert.ToBase64String([.. salt, .. nonce, .. tag, .. sealedBytes]);
        return new MailboxCode(payload, Show(code), expires);
    }

    /// <summary>Whether scanned text is one of these codes at all, so the phone can say so when it isn't.</summary>
    public static bool IsMailboxCode(string? scanned) => scanned?.Trim().StartsWith(Prefix, StringComparison.Ordinal) == true;

    /// <summary>Tidies what the person typed: capitals, with spaces, dashes and anything else left out.</summary>
    public static string Tidy(string typed) =>
        new([.. typed.ToUpperInvariant().Where(c => Alphabet.Contains(c, StringComparison.Ordinal))]);

    /// <summary>Opens a scanned code with the typed letters; the problem, said plainly, when it can't.</summary>
    public static (MailboxHandover? Mailbox, string? Problem) Open(string scanned, string typed, DateTimeOffset now, Func<string> newId)
    {
        if (!IsMailboxCode(scanned))
            return (null, "That QR code isn't a mailbox from Ignis. On the PC, open Settings, Mail and pick Put on a phone.");
        byte[] all;
        try
        {
            all = Convert.FromBase64String(scanned.Trim()[Prefix.Length..]);
        }
        catch (FormatException)
        {
            return (null, "The QR code didn't scan properly. Try again, holding the phone still.");
        }
        if (all.Length <= SaltSize + NonceSize + TagSize)
            return (null, "The QR code didn't scan properly. Try again, holding the phone still.");
        var code = Tidy(typed);
        if (code.Length != CodeLength)
            return (null, $"The code is {CodeLength} letters and numbers, as the PC shows it.");

        var salt = all[..SaltSize];
        var nonce = all[SaltSize..(SaltSize + NonceSize)];
        var tag = all[(SaltSize + NonceSize)..(SaltSize + NonceSize + TagSize)];
        var sealedBytes = all[(SaltSize + NonceSize + TagSize)..];
        var plain = new byte[sealedBytes.Length];
        try
        {
            using var aes = new AesGcm(Key(code, salt), TagSize);
            aes.Decrypt(nonce, sealedBytes, tag, plain, Encoding.ASCII.GetBytes(Prefix));
        }
        catch (AuthenticationTagMismatchException)
        {
            return (null, "That code doesn't fit this QR code. Check it against the PC.");
        }

        var inside = JsonSerializer.Deserialize<Sealed>(plain, Json);
        if (inside is null)
            return (null, "The QR code didn't scan properly. Try again, holding the phone still.");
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
            Signature = inside.Signature,
        };
        return (new MailboxHandover(account, inside.Password), null);
    }

    private static string NewCode() =>
        new([.. Enumerable.Range(0, CodeLength).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)])]);

    private static string Show(string code) => code[..4] + "-" + code[4..];

    private static byte[] Key(string code, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(code), salt, Iterations, HashAlgorithmName.SHA256, 32);
}
