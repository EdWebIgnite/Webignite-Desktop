using System.Text.Json;
using System.Text.Json.Serialization;
using Webignite.Core.Mail;

namespace Webignite.Core.Phone;

/// <summary>What the phone needs to sign in to the sync server as the person signed in on the PC.</summary>
/// <param name="ServerAddress">The sync server, as the PC uses it.</param>
/// <param name="Email">Whose account it is, to show.</param>
/// <param name="Token">The one-time code the server gave the PC for this phone.</param>
/// <param name="TransferKey">What unlocks the workspace key the server keeps with that code.</param>
/// <param name="PersonalKey">The PC's personal key (<see cref="PersonalLock"/>), for the person's calendar; null from an older Ignis.</param>
public sealed record PhoneSignInHandover(string ServerAddress, string Email, string Token, byte[] TransferKey, byte[]? PersonalKey = null);

/// <summary>A sign-in put in a QR code for the phone, and the code that unlocks it.</summary>
public sealed record PhoneSignInCode(string Payload, string Code, DateTimeOffset Expires);

/// <summary>
/// Signs the phone in to the sync server from the PC, with no password typed on the phone. The PC asks the server for
/// a one-time code (<see cref="Lasts"/>, used once), leaving with it the workspace key locked with a new key of its
/// own; the QR holds the code and that key, with the PC's personal key for the calendar, locked with 8 letters shown beside it (<see cref="QrLock"/>). So the
/// workspace key never travels unlocked, the server never has it unlocked, and a photo of the QR opens nothing once
/// the phone has used it or the time is up.
/// </summary>
public static class PhoneSignIn
{
    public const string Prefix = "IGNIS-SIGNIN-1:";

    /// <summary>How long the server keeps a one-time code: the same for the QR, so both run out together.</summary>
    public static readonly TimeSpan Lasts = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record Sealed(
        [property: JsonPropertyName("server")] string Server,
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("token")] string Token,
        [property: JsonPropertyName("key")] string Key,
        [property: JsonPropertyName("expires")] DateTimeOffset Expires,
        [property: JsonPropertyName("personal")] string? Personal = null);

    public static PhoneSignInCode Make(PhoneSignInHandover handover, DateTimeOffset expires)
    {
        ArgumentNullException.ThrowIfNull(handover);
        var inside = new Sealed(handover.ServerAddress, handover.Email, handover.Token, Convert.ToBase64String(handover.TransferKey), expires,
            handover.PersonalKey is { } personal ? Convert.ToBase64String(personal) : null);
        var (payload, code) = QrLock.Lock(Prefix, JsonSerializer.SerializeToUtf8Bytes(inside, Json));
        return new PhoneSignInCode(payload, code, expires);
    }

    /// <summary>Whether scanned text is a sign-in from Ignis at all.</summary>
    public static bool IsSignInCode(string? scanned) => QrLock.Is(Prefix, scanned);

    /// <summary>Opens a scanned sign-in with the typed letters; the problem, said plainly, when it can't.</summary>
    public static (PhoneSignInHandover? SignIn, string? Problem) Open(string scanned, string typed, DateTimeOffset now)
    {
        var (plain, trouble) = QrLock.Open(Prefix, scanned, typed);
        if (MailboxTransfer.Said(trouble, "That QR code isn't a sign-in from Ignis. On the PC, open Settings, Account and sync and pick Put Ignis on a phone.") is { } problem)
            return (null, problem);
        Sealed? inside;
        byte[] key;
        byte[]? personal;
        try
        {
            inside = JsonSerializer.Deserialize<Sealed>(plain!, Json);
            key = Convert.FromBase64String(inside?.Key ?? "");
            personal = inside?.Personal is { } p ? Convert.FromBase64String(p) : null;
        }
        catch (Exception e) when (e is JsonException or FormatException)
        {
            return (null, MailboxTransfer.Unreadable);
        }
        if (inside is null || key.Length != 32 || inside.Token.Length == 0 || personal is { Length: not PersonalLock.KeyBytes })
            return (null, MailboxTransfer.Unreadable);
        if (now > inside.Expires)
            return (null, "This QR code has run out. On the PC, pick Put Ignis on a phone again for a new one.");
        return (new PhoneSignInHandover(inside.Server, inside.Email, inside.Token, key, personal), null);
    }
}
