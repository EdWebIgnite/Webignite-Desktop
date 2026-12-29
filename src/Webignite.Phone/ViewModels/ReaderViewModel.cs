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

    /// <summary>Show pictures was tapped for this mail, so its viewer may fetch them.</summary>
    [ObservableProperty] public partial bool ShowsPictures { get; private set; }
    [ObservableProperty] public partial bool HasRemoteImages { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<MailAttachment> Attachments { get; private set; } = [];
    [ObservableProperty] public partial string? RepliesElsewhere { get; private set; }

    public bool HasAttachments => Attachments.Count > 0;

    partial void OnAttachmentsChanged(IReadOnlyList<MailAttachment> value) => OnPropertyChanged(nameof(HasAttachments));

    /// <summary>How long the mail may take before "Fetching the mail…" shows; one kept on the phone is there before that.</summary>
    private static readonly TimeSpan Slow = TimeSpan.FromMilliseconds(300);

    private Task? opening;

    public override Task ShownAsync()
    {
        // Shown again while it's being fetched, or once it's open: nothing more to do. One that failed is tried again.
        if (opening is { IsCompleted: false } || mime is not null)
            return opening ?? Task.CompletedTask;
        return opening = OpenAsync();
    }

    private sealed record Opened(byte[] Mime, MailBody? Body, string? Html, string? Problem);

    private async Task OpenAsync()
    {
        Opened? opened = null;
        var worked = await Busy(async () =>
        {
            // Fetched, unlocked and taken apart away from the screen, which is free to slide in meanwhile.
            var fetching = Task.Run(async () =>
            {
                var message = await Services.ReadMailAsync(Account, Summary.Folder, Summary.Uid);
                return TakeApart(message, allowPictures: false);
            });
            if (await Task.WhenAny(fetching, Task.Delay(Slow)) != fetching)
                Say("Fetching the mail…");
            opened = await fetching;
        });
        if (!worked || opened is null)
            return;
        Say(opened.Problem ?? "");
        Show(opened, allowPictures: false);
        if (Summary.Seen)
            return;
        // Read from now on, so whatever else is done to the mail meanwhile carries that along.
        Summary = Summary with { Seen = true };
        await Shell.MarkMail(Account, Summary, MailMark.Read, true, quiet: true);
    }

    // A mail too damaged to take apart is still kept, so it can be passed on.
    private static Opened TakeApart(byte[] message, bool allowPictures)
    {
        try
        {
            var body = MailReader.Read(message, allowPictures, forViewer: true);
            return new Opened(message, body, body.Html ?? MailHtml.FromText(body.Text), null);
        }
        catch (MailException e)
        {
            return new Opened(message, null, null, e.Message);
        }
    }

    private void Show(Opened opened, bool allowPictures)
    {
        mime = opened.Mime;
        if (opened.Body is not { } body)
            return;
        ShowsPictures = allowPictures;
        Html = opened.Html;
        HasRemoteImages = body.HasRemoteImages && !allowPictures;
        Attachments = body.Attachments;
        RepliesElsewhere = body.RepliesElsewhere;
    }

    [RelayCommand]
    private async Task ShowPictures()
    {
        if (mime is { } message)
            Show(await Task.Run(() => TakeApart(message, allowPictures: true)), allowPictures: true);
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
    private Task Archive() => BackAnd(() => Shell.ArchiveMail(Account, Summary));

    [RelayCommand]
    private async Task Delete()
    {
        if (InTrash)
        {
            IsAskingToDelete = true;
            return;
        }
        await BackAnd(() => Shell.TrashMail(Account, Summary));
    }

    [RelayCommand]
    private void DontDelete() => IsAskingToDelete = false;

    [RelayCommand]
    private async Task DeleteForGood()
    {
        IsAskingToDelete = false;
        if (await Busy(() => Services.MailAsync(mail => mail.DeleteAsync(Account, [Summary]))))
        {
            Shell.Done(this);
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
    internal Task MoveTo(MailFolder folder) =>
        BackAnd(() => Shell.MoveMail(Account, Summary, "Moved to " + folder.Name, mail => mail.MoveAsync(Account, [Summary], folder.Path)));

    /// <summary>Back to the list straight away, past the folder picker too, while the mail server does what was asked.</summary>
    private Task BackAnd(Func<Task> work)
    {
        while (Shell.Current is not MailListViewModel && Shell.Back())
        {
        }
        return work();
    }

    [RelayCommand]
    private async Task MarkUnread()
    {
        ShowsMore = false;
        Shell.Back();
        Shell.Tell("Marked unread.");
        await Shell.MarkMail(Account, Summary, MailMark.Read, false);
    }

    [RelayCommand]
    private async Task Flag()
    {
        ShowsMore = false;
        var on = !Summary.Flagged;
        Summary = Summary with { Flagged = on };
        OnPropertyChanged(nameof(IsFlagged));
        Shell.Tell(on ? "Flagged." : "Flag taken off.");
        if (!await Shell.MarkMail(Account, Summary, MailMark.Important, on))
            Summary = Summary with { Flagged = !on };
        OnPropertyChanged(nameof(IsFlagged));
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
