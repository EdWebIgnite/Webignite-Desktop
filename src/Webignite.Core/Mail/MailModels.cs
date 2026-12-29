namespace Webignite.Core.Mail;

public enum FolderRole
{
    Inbox,
    Drafts,
    Sent,
    Archive,
    Junk,
    Trash,
    Other,
}

public sealed record MailFolder
{
    public required string AccountId { get; init; }

    /// <summary>The server's full name for the folder, e.g. "INBOX" or "INBOX.Sent".</summary>
    public required string Path { get; init; }

    public required string Name { get; init; }
    public FolderRole Role { get; init; } = FolderRole.Other;
    public int Unread { get; init; }
    public int Total { get; init; }

    /// <summary>Changes when the server renumbers the folder; cached mail is then dropped and fetched again.</summary>
    public uint UidValidity { get; init; }

    public DateTimeOffset? Synced { get; init; }

    /// <summary>What the server puts between a folder and one inside it, "." or "/"; null when it isn't known yet.</summary>
    public string? Separator { get; init; }

    /// <summary>The server itself says this is its Sent, Trash and so on, rather than Ignis going by the name.</summary>
    public bool ServerSays { get; init; }

    /// <summary>
    /// Which of the mail past the newest few hundred was unread or flagged at the last check, boiled down to one value, so
    /// marks changed elsewhere on older mail are noticed without reading all of it every time.
    /// </summary>
    public string? OlderMarks { get; init; }
}

public sealed record MailPerson(string? Name, string Address)
{
    public string Display => string.IsNullOrWhiteSpace(Name) ? Address : Name.Trim();
    /// <summary>
    /// "Thandi Mokoena &lt;thandi@k.co.za&gt;", for an address box. A name with a comma, semicolon or angle bracket in
    /// it ("Mokoena, Thandi", as Outlook writes names) is put in quotes, so the box reads it back as one person.
    /// </summary>
    public override string ToString()
    {
        if (string.IsNullOrWhiteSpace(Name))
            return Address;
        var name = Name.Trim().Replace("\"", "", StringComparison.Ordinal);
        return name.AsSpan().IndexOfAny(",;<>") >= 0 ? $"\"{name}\" <{Address}>" : $"{name} <{Address}>";
    }
}

/// <summary>What the message list needs to know about one mail, without its body.</summary>
public sealed record MailSummary
{
    public required string AccountId { get; init; }
    public required string Folder { get; init; }
    public required uint Uid { get; init; }
    public string? MessageId { get; init; }
    public string? InReplyTo { get; init; }
    public DateTimeOffset Date { get; init; }
    public MailPerson? From { get; init; }
    public IReadOnlyList<MailPerson> To { get; init; } = [];
    public IReadOnlyList<MailPerson> Cc { get; init; } = [];
    public string Subject { get; init; } = "";
    public string Preview { get; init; } = "";
    public bool Seen { get; init; }

    /// <summary>The IMAP \Flagged mark, shown in the app as Important. Phones show it as a flag or a star.</summary>
    public bool Flagged { get; init; }

    /// <summary>The IMAP keywords on the mail, which is where categories are kept.</summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    public bool Answered { get; init; }
    public bool HasAttachments { get; init; }
    public long Size { get; init; }
}

/// <summary>How to be taken off a mailing list: its web page, or the address to mail and the subject to give.</summary>
public sealed record Unsubscribing(Uri? Page, string? Address, string? Subject);

public sealed record MailAttachment(string FileName, string ContentType, long Size, int Index);

/// <summary>A downloaded message, ready to show: sanitised HTML or plain text, and its attachments.</summary>
public sealed record MailBody
{
    public string? Html { get; init; }
    public string Text { get; init; } = "";
    public IReadOnlyList<MailAttachment> Attachments { get; init; } = [];

    /// <summary>Whether the HTML asks for pictures from the internet, which stay blocked until you allow them.</summary>
    public bool HasRemoteImages { get; init; }

    /// <summary>The calendar invite the mail carries (an .ics, as Outlook, Teams, Google and Zoom send), as text; null when it has none.</summary>
    public string? Calendar { get; init; }

    /// <summary>Set on drafts saved by Claude or ChatGPT: who drafted it.</summary>
    public string? DraftedBy { get; init; }

    /// <summary>
    /// Where replies go, when that's somewhere other than the sender's own domain: a sign a mail pretending to be
    /// from a client could send answers elsewhere. Null when replies go back to the sender.
    /// </summary>
    public string? RepliesElsewhere { get; init; }
}
