using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// One mail, read: who it's from and to, when, the mail itself in the phone's built-in viewer with pictures from the
/// internet held back until asked for (as on the PC), and its attachments. Opening it marks it read.
/// </summary>
public sealed partial class ReaderViewModel(PhoneShell shell, MailAccount account, MailSummary summary) : PhonePage(shell)
{
    private byte[]? mime;

    public MailAccount Account { get; } = account;
    public MailSummary Summary { get; private set; } = summary;

    public override string Title => "";

    public string Subject => Summary.Subject.Length > 0 ? Summary.Subject : "(no subject)";
    public string From => Summary.From?.Display ?? "(no sender)";
    public string FromAddress => Summary.From?.Address ?? "";
    public string To => string.Join(", ", Summary.To.Concat(Summary.Cc).Select(p => p.Display));
    public string When => TimeZoneInfo.ConvertTime(Summary.Date, Services.Clock.LocalTimeZone).ToString("f", CultureInfo.CurrentCulture);

    [ObservableProperty] public partial string? Html { get; private set; }
    [ObservableProperty] public partial bool HasRemoteImages { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<MailAttachment> Attachments { get; private set; } = [];
    [ObservableProperty] public partial string? RepliesElsewhere { get; private set; }

    public bool HasAttachments => Attachments.Count > 0;

    partial void OnAttachmentsChanged(IReadOnlyList<MailAttachment> value) => OnPropertyChanged(nameof(HasAttachments));

    public override async Task ShownAsync()
    {
        if (mime is not null)
            return;
        Say("Fetching the mail…");
        if (!await Busy(async () => mime = await Services.Mail.GetMessageAsync(Account, Summary.Folder, Summary.Uid)))
            return;
        Say("");
        Show(allowPictures: false);
        if (!Summary.Seen)
            await MarkRead();
    }

    private void Show(bool allowPictures)
    {
        var body = MailReader.Read(mime!, allowPictures, forViewer: true);
        Html = body.Html ?? MailHtml.FromText(body.Text);
        HasRemoteImages = body.HasRemoteImages && !allowPictures;
        Attachments = body.Attachments;
        RepliesElsewhere = body.RepliesElsewhere;
    }

    [RelayCommand]
    private void ShowPictures()
    {
        if (mime is not null)
            Show(allowPictures: true);
    }

    private async Task MarkRead()
    {
        try
        {
            var marked = await Services.Mail.MarkAsync(Account, [Summary], MailMark.Read, true);
            if (marked.Count > 0)
                Summary = marked[0];
        }
        catch (MailException e)
        {
            PhoneBackground.Note("Marking a mail read", e);
        }
    }
}

public static class ReaderConverters
{
    /// <summary>An attachment's size, e.g. 240 KB or 1.4 MB.</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter Size =
        new Avalonia.Data.Converters.FuncValueConverter<long, string>(bytes => Show(bytes));

    public static string Show(long bytes) => bytes switch
    {
        < 1024 => bytes.ToString(CultureInfo.CurrentCulture) + " B",
        < 1024 * 1024 => (bytes / 1024).ToString(CultureInfo.CurrentCulture) + " KB",
        _ => (bytes / (1024.0 * 1024)).ToString("0.0", CultureInfo.CurrentCulture) + " MB",
    };
}
