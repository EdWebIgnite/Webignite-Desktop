namespace Webignite.Core.Mail;

public enum MailScopeKind { Inbox, Client, Project }

/// <summary>Which mail a mailbox on a client's page or on My pages shows: every inbox, one client's mail, or the mail filed under one project.</summary>
public sealed record MailScope(MailScopeKind Kind, string? Id = null)
{
    public static MailScope Inbox { get; } = new(MailScopeKind.Inbox);
    public static MailScope Client(string id) => new(MailScopeKind.Client, id);
    public static MailScope Project(string id) => new(MailScopeKind.Project, id);

    /// <summary>How it is kept with a widget: "inbox", "client:abc" or "project:abc".</summary>
    public string Key => Kind switch
    {
        MailScopeKind.Client => "client:" + Id,
        MailScopeKind.Project => "project:" + Id,
        _ => "inbox",
    };

    /// <summary>Read back from <see cref="Key"/>; null for anything else.</summary>
    public static MailScope? Parse(string? key) => key?.Split(':', 2) switch
    {
        ["inbox"] => Inbox,
        ["client", { Length: > 0 } id] => Client(id),
        ["project", { Length: > 0 } id] => Project(id),
        _ => null,
    };
}

/// <summary>What is shown of a mailbox's mail.</summary>
public enum MailSide { All, Received, Sent, Unread }

public static class MailSides
{
    public static string Label(MailSide side) => side.ToString();

    /// <summary>Whether a mail is shown: sent is mail from one of our own addresses.</summary>
    public static bool Keep(MailSummary mail, MailSide side, IReadOnlySet<string> own)
    {
        var sent = mail.From is { } from && own.Contains(from.Address);
        return side switch
        {
            MailSide.Received => !sent,
            MailSide.Sent => sent,
            MailSide.Unread => !mail.Seen,
            _ => true,
        };
    }

    public static string Empty(MailSide side) => side switch
    {
        MailSide.Received => "Nothing received.",
        MailSide.Sent => "Nothing sent.",
        MailSide.Unread => "No unread mail.",
        _ => "",
    };
}
