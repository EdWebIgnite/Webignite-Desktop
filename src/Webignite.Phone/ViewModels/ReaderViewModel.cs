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

    /// <summary>The mail as it came from the server, once fetched; for tests that check what was opened.</summary>
    internal byte[]? Mime => mime;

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

    private MailFolder? Folder => Services.Store.ListMailFolders(Account.Id).FirstOrDefault(f => f.Path == Summary.Folder);

    /// <summary>In Trash, Delete removes the mail for good, so it asks first.</summary>
    public bool InTrash => Folder?.Role == FolderRole.Trash;

    public bool IsFlagged => Summary.Flagged;

    [ObservableProperty] public partial bool IsAskingToDelete { get; private set; }
    [ObservableProperty] public partial bool ShowsMore { get; private set; }

    [RelayCommand]
    private void Reply() => Answer(all: false);

    [RelayCommand]
    private void ReplyAll() => Answer(all: true);

    private void Answer(bool all)
    {
        if (mime is null)
            return;
        var own = Services.Store.ListMailAccounts().Select(a => a.Address).ToList();
        Shell.Go(new ComposeViewModel(Shell, Account, MailComposer.Reply(mime, Account, own, all), answering: Summary));
    }

    [RelayCommand]
    private void Forward()
    {
        if (mime is not null)
            Shell.Go(new ComposeViewModel(Shell, Account, MailComposer.Forward(mime, Account), source: mime));
    }

    [RelayCommand]
    private Task Archive() => Move("Archived", null, () => Services.Mail.ArchiveAsync(Account, [Summary]));

    [RelayCommand]
    private async Task Delete()
    {
        if (InTrash)
        {
            IsAskingToDelete = true;
            return;
        }
        await Move("Moved to Trash", null, () => Services.Mail.DeleteAsync(Account, [Summary]));
    }

    [RelayCommand]
    private void DontDelete() => IsAskingToDelete = false;

    [RelayCommand]
    private async Task DeleteForGood()
    {
        IsAskingToDelete = false;
        if (await Busy(() => Services.Mail.DeleteAsync(Account, [Summary])))
        {
            Shell.Back();
            Shell.Tell("Deleted for good.");
        }
    }

    [RelayCommand]
    private void ToggleMore() => ShowsMore = !ShowsMore;

    [RelayCommand]
    private void PickFolder()
    {
        ShowsMore = false;
        Shell.Go(new MovePickerViewModel(Shell, this));
    }

    /// <summary>Moves the mail to one of the mailbox's folders, from the folder picker.</summary>
    internal Task MoveTo(MailFolder folder) => Move("Moved to " + folder.Name, folder, () => Services.Mail.MoveAsync(Account, [Summary], folder.Path));

    /// <summary>Archive, Delete and Move: back to the list, with Undo on the note to put the mail back where it was.</summary>
    private async Task Move(string said, MailFolder? to, Func<Task<IReadOnlyList<MailMoved>>> move)
    {
        IReadOnlyList<MailMoved> moved = [];
        if (!await Busy(async () => moved = await move()))
            return;
        // Back past the folder picker too, to the list the mail was in.
        while (Shell.Current is not MailListViewModel && Shell.Back())
        {
        }
        Shell.Tell(said, actionText: moved.Count > 0 ? "Undo" : null, action: moved.Count > 0 ? () => PutBack(moved) : null,
            lasts: TimeSpan.FromSeconds(8));
    }

    private async Task PutBack(IReadOnlyList<MailMoved> moved)
    {
        try
        {
            foreach (var (_, folder, mail) in MailMoves.PutBack(moved))
                await Services.Mail.MoveAsync(Account, mail, folder);
            if (Shell.Current is MailListViewModel list)
                await list.Refresh();
        }
        catch (MailException e)
        {
            Shell.Tell(e.Message, problem: true);
        }
    }

    [RelayCommand]
    private async Task MarkUnread()
    {
        ShowsMore = false;
        if (await Busy(() => Services.Mail.MarkAsync(Account, [Summary], MailMark.Read, false)))
        {
            Shell.Back();
            Shell.Tell("Marked unread.");
        }
    }

    [RelayCommand]
    private async Task Flag()
    {
        ShowsMore = false;
        var on = !Summary.Flagged;
        IReadOnlyList<MailSummary> marked = [];
        if (await Busy(async () => marked = await Services.Mail.MarkAsync(Account, [Summary], MailMark.Important, on)))
        {
            Summary = marked.Count > 0 ? marked[0] : Summary with { Flagged = on };
            OnPropertyChanged(nameof(IsFlagged));
            Shell.Tell(on ? "Flagged." : "Flag taken off.");
        }
    }

    [RelayCommand]
    private async Task OpenAttachment(MailAttachment attachment)
    {
        if (mime is null)
            return;
        try
        {
            await Services.Phone.OpenFileAsync(attachment.FileName, attachment.ContentType, AttachmentData(attachment));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            PhoneBackground.Note("Opening an attachment", e);
            Shell.Tell($"{attachment.FileName} couldn't be opened. Save it and open it from Files.", problem: true);
        }
    }

    [RelayCommand]
    private async Task SaveAttachment(MailAttachment attachment)
    {
        if (mime is null)
            return;
        try
        {
            if (await Services.Phone.SaveFileAsync(attachment.FileName, AttachmentData(attachment)))
                Shell.Tell($"Saved {attachment.FileName}.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            PhoneBackground.Note("Saving an attachment", e);
            Shell.Tell($"{attachment.FileName} couldn't be saved.", problem: true);
        }
    }

    private byte[] AttachmentData(MailAttachment attachment)
    {
        using var data = new MemoryStream();
        MailReader.SaveAttachment(mime!, attachment.Index, data);
        return data.ToArray();
    }
}

public static class ReaderConverters
{
    /// <summary>An attachment's size, e.g. 240 KB or 1.4 MB.</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter Size =
        new Avalonia.Data.Converters.FuncValueConverter<long, string>(bytes => Show(bytes));

    /// <summary>The flag line in More: "Flag" or "Take the flag off".</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter FlagText =
        new Avalonia.Data.Converters.FuncValueConverter<bool, string>(flagged => flagged ? "Take the flag off" : "Flag");

    public static string Show(long bytes) => bytes switch
    {
        < 1024 => bytes.ToString(CultureInfo.CurrentCulture) + " B",
        < 1024 * 1024 => (bytes / 1024).ToString(CultureInfo.CurrentCulture) + " KB",
        _ => (bytes / (1024.0 * 1024)).ToString("0.0", CultureInfo.CurrentCulture) + " MB",
    };
}
