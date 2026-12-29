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
/// <param name="conversation">The conversation's mails in the list it was opened from, which Archive, Delete, Snooze, Junk and Move take along; the mail alone otherwise.</param>
public sealed partial class ReaderViewModel(PhoneShell shell, MailAccount account, MailSummary summary, IReadOnlyList<MailSummary>? conversation = null) : PhonePage(shell)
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

    /// <summary>When it came, as the list says it: the time today, else the day.</summary>
    public string ShortWhen => Core.Phone.PhoneDates.ForList(Summary.Date, Services.Now, Services.Clock.LocalTimeZone, CultureInfo.CurrentCulture);

    /// <summary>The sender's address, everyone it went to and the full date, shown after a tap on the sender; the subject in full with them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubjectLines))]
    public partial bool ShowsDetails { get; private set; }

    /// <summary>A long subject is cut after three lines until the details are asked for; 0 is no limit.</summary>
    public int SubjectLines => ShowsDetails ? 0 : 3;

    [RelayCommand]
    private void ToggleDetails() => ShowsDetails = !ShowsDetails;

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

    private Action? stopFetching;

    public override void Closed()
    {
        base.Closed();
        stopFetching?.Invoke();
    }

    private sealed record Opened(byte[] Mime, MailBody? Body, string? Html, string? Problem, Unsubscribing? Off = null);

    private async Task OpenAsync()
    {
        Opened? opened = null;
        // Closed before a big mail has come: its fetching stops, so the mailbox is free for the next mail at once.
        using var source = new CancellationTokenSource();
        var (cancel, stop) = (source.Token, (Action)source.Cancel);
        stopFetching = stop;
        bool worked;
        try
        {
            worked = await Busy(async () =>
            {
                // Fetched, unlocked and taken apart away from the screen, which is free to slide in meanwhile.
                var fetching = Task.Run(async () =>
                {
                    var message = await Services.ReadMailAsync(Account, Summary.Folder, Summary.Uid, cancel);
                    return TakeApart(message, allowPictures: false);
                }, cancel);
                if (await Task.WhenAny(fetching, Task.Delay(Slow, cancel)) != fetching)
                    Say("Fetching the mail…");
                opened = await fetching;
            });
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (stopFetching == stop)
                stopFetching = null;
        }
        if (!worked || opened is null)
            return;
        Say(opened.Problem ?? "");
        Show(opened, allowPictures: false);
        FindOthersAsync().Forget("Looking for the rest of the conversation");
        // The list's row stands for the whole conversation and is unread while any mail of it is, so opening it reads
        // them all, as Gmail and Outlook have it: the row would stay bold otherwise, however often it was opened.
        List<MailAt> unread = [.. All.Where(m => !m.Mail.Seen)];
        if (unread.Count == 0)
            return;
        // Read from now on, so whatever else is done to the mail meanwhile carries that along.
        Summary = Summary with { Seen = true };
        conversation = conversation?.Select(m => m with { Seen = true }).ToList();
        await Shell.MarkMail(unread, MailMark.Read, true, quiet: true);
    }

    // A mail too damaged to take apart is still kept, so it can be passed on.
    private static Opened TakeApart(byte[] message, bool allowPictures)
    {
        try
        {
            // As it was sent, made safe: the phone's viewer is a browser's, and lays the mail out by the mail's own
            // rules for a narrow screen. The tidying the PC's viewer needs works those rules out for a pane 700 wide and
            // takes the style sheets away, which left a newsletter in its desktop layout here.
            var body = MailReader.Read(message, allowPictures);
            return new Opened(message, body, body.Html ?? MailHtml.FromText(body.Text), null, MailReader.Unsubscribe(message));
        }
        catch (MailException e)
        {
            return new Opened(message, null, null, e.Message);
        }
    }

    private void Show(Opened opened, bool allowPictures)
    {
        mime = opened.Mime;
        unsubscribing = opened.Off;
        OnPropertyChanged(nameof(CanUnsubscribe));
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
    private Task Reply() => Answer(all: false);

    [RelayCommand]
    private Task ReplyAll() => Answer(all: true);

    private Task Answer(bool all) => Write(message => MailComposer.Reply(message, Account, [.. Services.Store.ListMailAccounts().Select(a => a.Address)], all),
        (start, _) => new ComposeViewModel(Shell, Account, start, answering: Summary));

    [RelayCommand]
    private Task Forward() => Write(message => MailComposer.Forward(message, Account),
        (start, message) => new ComposeViewModel(Shell, Account, start, source: message));

    private bool writing;

    // The mail is taken apart again for the answer, quotes, files and all, away from the thread that draws the screen.
    private async Task Write(Func<byte[], OutgoingMail> start, Func<OutgoingMail, byte[], ComposeViewModel> page)
    {
        if (mime is not { } message || writing)
            return;
        writing = true;
        try
        {
            var mail = await Task.Run(() => start(message));
            if (Shell.Current == this)
                Shell.Go(page(mail, message));
        }
        finally
        {
            writing = false;
        }
    }

    [RelayCommand]
    private Task Archive() => BackAnd(() => Shell.ArchiveMail(All));

    // The mail as it is now, with the rest of its conversation.
    private List<MailAt> All => [.. (conversation ?? [Summary]).Select(m => new MailAt(Account, m.Uid == Summary.Uid && m.Folder == Summary.Folder ? Summary : m))];

    /// <summary>The other mails of the conversation on this phone, sent ones too, newest first; tapping one opens it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOthers), nameof(OthersText))]
    public partial IReadOnlyList<OtherMail> Others { get; private set; } = [];

    public bool HasOthers => Others.Count > 0;

    public string OthersText => Others.Count == 1 ? "1 more in this conversation" : Others.Count + " more in this conversation";

    [ObservableProperty] public partial bool ShowsOthers { get; private set; }

    [RelayCommand]
    private void ToggleOthers() => ShowsOthers = !ShowsOthers;

    [RelayCommand]
    private void OpenOther(OtherMail other) => Shell.Go(new ReaderViewModel(Shell, Account, other.Mail));

    private async Task FindOthersAsync()
    {
        var (store, now, zone) = (Services.Store, Services.Now, Services.Clock.LocalTimeZone);
        var topic = MailThreads.Topic(Summary.Subject);
        var mail = Summary;
        Others = await Task.Run(() =>
        {
            var own = store.ListMailAccounts().Select(a => a.Address).ToList();
            var leftOut = store.ListMailFolders(mail.AccountId).Where(f => f.Role is FolderRole.Trash or FolderRole.Junk or FolderRole.Drafts).Select(f => f.Path).ToHashSet();
            var near = store.FindMail([mail.AccountId], m => !leftOut.Contains(m.Folder)
                && (MailThreads.Topic(m.Subject) == topic || m.InReplyTo is { } to && to == mail.MessageId || m.MessageId is { } id && id == mail.InReplyTo), 500);
            var thread = MailThreads.Group(near.Append(mail).DistinctBy(MailKey.Of), own: own).FirstOrDefault(t => t.Messages.Any(m => MailKey.Of(m) == MailKey.Of(mail)));
            return (IReadOnlyList<OtherMail>)[.. (thread?.Messages ?? []).Where(m => MailKey.Of(m) != MailKey.Of(mail))
                // The same mail in two folders (a copy in Archive, say) is one mail to read.
                .DistinctBy(m => m.MessageId ?? m.Folder + m.Uid).OrderByDescending(m => m.Date)
                .Select(m => new OtherMail(m, own.Contains(m.From?.Address ?? "", StringComparer.OrdinalIgnoreCase) ? "You" : m.From?.Display ?? "(no sender)",
                    Core.Phone.PhoneDates.ForList(m.Date, now, zone, CultureInfo.CurrentCulture)))];
        });
    }

    [RelayCommand]
    private void Snooze()
    {
        ShowsMore = false;
        var mail = All;
        Shell.Go(Shell.PickSnooze(when => BackAnd(() => Shell.SnoozeMail(mail, when)).Forget("Snoozing mail")));
    }

    private Unsubscribing? unsubscribing;

    /// <summary>The mail says how to be taken off its list.</summary>
    public bool CanUnsubscribe => unsubscribing is not null;

    /// <summary>Opens the list's own page, or a mail to it ready to send: nothing goes without the person seeing it.</summary>
    [RelayCommand]
    private void Unsubscribe()
    {
        ShowsMore = false;
        if (unsubscribing?.Page is { } page)
            Services.Phone.OpenLink(page);
        else if (unsubscribing is { Address: { } to } way)
            Shell.Go(new ComposeViewModel(Shell, Account, new OutgoingMail { AccountId = Account.Id, To = [new MailPerson(null, to)], Subject = way.Subject ?? "Unsubscribe" }));
    }


    [RelayCommand]
    private async Task Delete()
    {
        if (InTrash)
        {
            IsAskingToDelete = true;
            return;
        }
        await BackAnd(() => Shell.TrashMail(All));
    }

    [RelayCommand]
    private void DontDelete() => IsAskingToDelete = false;

    [RelayCommand]
    private async Task DeleteForGood()
    {
        IsAskingToDelete = false;
        var gone = Summary;
        if (await Busy(() => Services.MailAsync(async mail =>
            {
                await mail.DeleteAsync(Account, [gone]);
                Services.Recount(Account.Id, MailFolders.MoveChange([gone], []));
            })))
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
        Shell.Go(new MovePickerViewModel(Shell, All));
    }

    /// <summary>In Junk, the button puts the mail back in the inbox.</summary>
    public bool InJunk => Folder?.Role == FolderRole.Junk;

    public string JunkText => InJunk ? "Not junk" : "Move to Junk";

    [RelayCommand]
    private Task Junk() => BackAnd(() => Shell.JunkMail(All));

    /// <summary>Back to the list straight away, while the mail server does what was asked.</summary>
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
            await Services.Phone.OpenFileAsync(attachment.FileName, attachment.ContentType, await AttachmentData(attachment));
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
            if (await Services.Phone.SaveFileAsync(attachment.FileName, await AttachmentData(attachment)))
                Shell.Tell($"Saved {attachment.FileName}.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            PhoneBackground.Note("Saving an attachment", e);
            Shell.Tell($"{attachment.FileName} couldn't be saved.", problem: true);
        }
    }

    // The whole mail is taken apart again to get the file out of it, which a big one takes a while over: away from the
    // thread that draws the screen.
    private Task<byte[]> AttachmentData(MailAttachment attachment)
    {
        var message = mime!;
        return Task.Run(() =>
        {
            using var data = new MemoryStream();
            MailReader.SaveAttachment(message, attachment.Index, data);
            return data.ToArray();
        });
    }
}

/// <summary>Another mail of the conversation: who wrote it and when.</summary>
public sealed record OtherMail(MailSummary Mail, string From, string When)
{
    public string Preview => Mail.Preview;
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
