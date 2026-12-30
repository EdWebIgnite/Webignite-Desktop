using System.Text.Json;

namespace Webignite.Core.Mail;

/// <summary>
/// Microsoft's own sign-in for mail (Outlook.com, Hotmail, Live and Microsoft 365), which is the only way it lets a mail
/// program in: the person signs in on Microsoft's page in their browser, and Ignis gets a token to read and send that
/// mailbox's mail, never the password. What is kept for the mailbox, where a password would be, is the refresh token;
/// it is swapped for a short-lived access token each time Ignis signs in to the mail servers (XOAUTH2). This is the
/// part that needs no network: the addresses, what is asked for, and reading Microsoft's answers.
/// </summary>
public static class MicrosoftMail
{
    /// <summary><see cref="MailAccount.SignInWith"/> for a mailbox signed in this way.</summary>
    public const string Name = "microsoft";

    /// <summary>
    /// The id of Ignis's registration with Microsoft (the Application (client) ID), made by Webignite for work, school
    /// and personal accounts, as a public client that answers on http://localhost. It says which app is asking and is
    /// not a secret: a desktop app has none. Were it empty, Microsoft's mail couldn't be added, and the app says so.
    /// </summary>
    public static string ClientId { get; } = "20085e16-cee2-404c-92dc-78bc6620fe9e";

    /// <summary>Whether Microsoft's sign-in can be offered.</summary>
    public static bool Ready => ClientId.Length > 0;

    /// <summary>Reading and sending mail, and staying signed in.</summary>
    public const string Scope = "https://outlook.office.com/IMAP.AccessAsUser.All https://outlook.office.com/SMTP.Send offline_access";

    /// <summary>For work, school and personal accounts alike.</summary>
    public static Uri TokenAddress { get; } = new("https://login.microsoftonline.com/common/oauth2/v2.0/token");

    /// <summary>The page the person signs in on, with their address filled in.</summary>
    public static Uri SignInPage(string clientId, string redirect, string state, string challenge, string? address)
    {
        var query = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["response_type"] = "code",
            ["redirect_uri"] = redirect,
            ["response_mode"] = "query",
            ["scope"] = Scope,
            ["state"] = state,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account",
        };
        if (!string.IsNullOrWhiteSpace(address))
            query["login_hint"] = address.Trim();
        return new Uri("https://login.microsoftonline.com/common/oauth2/v2.0/authorize?"
            + string.Join("&", query.Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value))));
    }

    /// <summary>What is sent to swap the code from the sign-in page for tokens.</summary>
    public static Dictionary<string, string> ForCode(string clientId, string code, string redirect, string verifier) => new()
    {
        ["client_id"] = clientId,
        ["grant_type"] = "authorization_code",
        ["code"] = code,
        ["redirect_uri"] = redirect,
        ["code_verifier"] = verifier,
        ["scope"] = Scope,
    };

    /// <summary>What is sent to get a new access token.</summary>
    public static Dictionary<string, string> ForRefresh(string clientId, string refreshToken) => new()
    {
        ["client_id"] = clientId,
        ["grant_type"] = "refresh_token",
        ["refresh_token"] = refreshToken,
        ["scope"] = Scope,
    };

    /// <summary>
    /// Reads Microsoft's answer to either. <see cref="MicrosoftTokens.Problem"/> is set when it said no, and
    /// <see cref="MicrosoftTokens.SignInAgain"/> when only the person signing in again will help.
    /// </summary>
    public static MicrosoftTokens Read(string? json)
    {
        JsonElement reply;
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            reply = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return new MicrosoftTokens { Problem = "Microsoft's answer couldn't be read." };
        }
        if (reply.ValueKind != JsonValueKind.Object)
            return new MicrosoftTokens { Problem = "Microsoft's answer couldn't be read." };
        if (Text(reply, "error") is { } error)
        {
            // invalid_grant: the sign-in ran out, was taken back, or the password changed. interaction_required: Microsoft wants to ask something.
            var again = error is "invalid_grant" or "interaction_required" or "consent_required" or "login_required";
            return new MicrosoftTokens { SignInAgain = again, Problem = FirstLine(Text(reply, "error_description")) ?? error };
        }
        if (Text(reply, "access_token") is not { } access)
            return new MicrosoftTokens { Problem = "Microsoft sent no sign-in token." };
        var seconds = reply.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 0;
        return new MicrosoftTokens { Access = access, Refresh = Text(reply, "refresh_token"), Lasts = TimeSpan.FromSeconds(Math.Max(0, seconds)) };
    }

    private static string? Text(JsonElement reply, string name) =>
        reply.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    // Microsoft's descriptions run on with a trace id, a correlation id and a timestamp on lines of their own.
    private static string? FirstLine(string? text) =>
        text?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
}

/// <summary>What Microsoft answered: the tokens, or what went wrong.</summary>
public sealed record MicrosoftTokens
{
    /// <summary>Signs in to the mail servers for about an hour.</summary>
    public string Access { get; init; } = "";

    /// <summary>Gets the next access token. Microsoft sends a new one with every answer; null when it didn't.</summary>
    public string? Refresh { get; init; }

    public TimeSpan Lasts { get; init; }
    public string? Problem { get; init; }

    /// <summary>Only signing in again on Microsoft's page will help.</summary>
    public bool SignInAgain { get; init; }
}
