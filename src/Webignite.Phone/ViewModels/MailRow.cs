using CommunityToolkit.Mvvm.ComponentModel;
using Webignite.Core.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// A mail in the list: who it's from, the subject, a line of it and when. With conversations it is the newest of the
/// folder's mails in one, and stands for them all. The row stays and changes in place.
/// </summary>
/// <param name="outgoing">The mail is in Sent or Drafts, where the row names who it goes to: the sender is the person themselves on every one.</param>
public sealed class MailRow(MailSummary summary, string when, string? folderName = null, IReadOnlyList<MailSummary>? conversation = null, bool outgoing = false) : ObservableObject
{
    /// <summary>The mail is in Sent or Drafts.</summary>
    public bool IsOutgoing { get; private set; } = outgoing;

    private MailWho.Who? to = outgoing ? MailWho.Outgoing(summary) : null;

    /// <summary>The conversation's mails in this folder, oldest first; the mail alone when it is on its own.</summary>
    public IReadOnlyList<MailSummary> Conversation { get; private set; } = conversation ?? [summary];

    public bool IsConversation => Conversation.Count > 1;

    public MailSummary Summary { get; private set; } = summary;

    /// <summary>"15:43" today, "Fri 17:43" this week, then the date.</summary>
    public string When { get; private set; } = when;

    /// <summary>In search results the folder the mail is in; with every inbox together, the mailbox it came to.</summary>
    public string? FolderName { get; private set; } = folderName;

    public MailKey Key => MailKey.Of(Summary);

    public bool ShowsFolder => FolderName is not null;

    /// <summary>Who the row names: the sender, or in Sent and Drafts who it goes to ("To Leah Green and 2 more").</summary>
    public string From => to?.Name ?? Summary.From?.Display ?? "(no sender)";

    /// <summary>Whose initials and colour the circle has: the one the row names.</summary>
    public string Face => to is null ? From : to.Person?.Display ?? "";

    /// <summary>How many mails the row stands for, after the sender; empty for one.</summary>
    public string Count => IsConversation ? Conversation.Count.ToString(System.Globalization.CultureInfo.CurrentCulture) : "";
    public string Subject => Summary.Subject.Length > 0 ? Summary.Subject : "(no subject)";
    public string Preview => Summary.Preview;
    public bool Unread => Conversation.Any(m => !m.Seen);
    public bool HasAttachments => Conversation.Any(m => m.HasAttachments);
    public bool Flagged => Conversation.Any(m => m.Flagged);

    private bool picked;

    /// <summary>Picked with others, to file or mark them together: a tick in place of the initials.</summary>
    public bool IsPicked
    {
        get => picked;
        set => SetProperty(ref picked, value);
    }

    // Everything the row shows, to tell whether it has to be drawn again.
    private (string, string, string, string, string?, string, bool, bool, bool) Shown =>
        (From, Subject, Preview, When, FolderName, Count, Unread, HasAttachments, Flagged);

    /// <summary>Takes over what a newer reading of the same mail says, and says so only when it looks different.</summary>
    public void Take(MailRow newer)
    {
        var before = Shown;
        (Summary, When, FolderName, Conversation, IsOutgoing, to) = (newer.Summary, newer.When, newer.FolderName, newer.Conversation, newer.IsOutgoing, newer.to);
        if (Shown != before)
            OnPropertyChanged(string.Empty);
    }
}
