using CommunityToolkit.Mvvm.ComponentModel;
using Webignite.Core.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>A mail in the list: who it's from, the subject, a line of it and when. The row stays and changes in place.</summary>
public sealed class MailRow(MailSummary summary, string when, string? folderName = null) : ObservableObject
{
    public MailSummary Summary { get; private set; } = summary;

    /// <summary>"15:43" today, "Fri 17:43" this week, then the date.</summary>
    public string When { get; private set; } = when;

    /// <summary>In search results the folder the mail is in; with every inbox together, the mailbox it came to.</summary>
    public string? FolderName { get; private set; } = folderName;

    public MailKey Key => MailKey.Of(Summary);

    public bool ShowsFolder => FolderName is not null;
    public string From => Summary.From?.Display ?? "(no sender)";
    public string Subject => Summary.Subject.Length > 0 ? Summary.Subject : "(no subject)";
    public string Preview => Summary.Preview;
    public bool Unread => !Summary.Seen;
    public bool HasAttachments => Summary.HasAttachments;
    public bool Flagged => Summary.Flagged;

    // Everything the row shows, to tell whether it has to be drawn again.
    private (string, string, string, string, string?, bool, bool, bool) Shown =>
        (From, Subject, Preview, When, FolderName, Unread, HasAttachments, Flagged);

    /// <summary>Takes over what a newer reading of the same mail says, and says so only when it looks different.</summary>
    public void Take(MailRow newer)
    {
        var before = Shown;
        (Summary, When, FolderName) = (newer.Summary, newer.When, newer.FolderName);
        if (Shown != before)
            OnPropertyChanged(string.Empty);
    }
}
