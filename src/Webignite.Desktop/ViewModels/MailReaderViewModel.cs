using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>One open message: who, when, the body, attachments, and what you can do with it.</summary>
public partial class MailReaderViewModel(MailSummary summary, MailAccount account, AppServices services, MailViewModel owner) : ViewModelBase
{
    private byte[]? mime;

    public MailSummary Summary { get; private set; } = summary;
    public MailAccount Account => account;

    public string Subject => string.IsNullOrWhiteSpace(Summary.Subject) ? "(no subject)" : Summary.Subject;
    public string From => Summary.From?.ToString() ?? "Unknown sender";
    public string To => string.Join(", ", Summary.To.Select(p => p.ToString()));
    public string Cc => string.Join(", ", Summary.Cc.Select(p => p.ToString()));
    public bool HasCc => Summary.Cc.Count > 0;
    public string Date => Summary.Date.ToLocalTime().ToString("dddd, d MMMM yyyy, HH:mm");
    public bool IsImportant => Summary.Flagged;
    // Its categories, and the projects it's filed under (grey), as chips beside Reply.
    public IReadOnlyList<MailCategory> Categories => MailCategories.Of(owner.CategoriesAndProjects, Summary);
    public bool HasCategories => Categories.Count > 0;
    public bool IsDraft => services.Store.ListMailFolders(account.Id).Any(f => f.Path == Summary.Folder && f.Role == FolderRole.Drafts);
    public bool IsNotDraft => !IsDraft;
    public bool CanWrite => mime is not null;

    /// <summary>The whole conversation this mail is in, oldest first. Just this mail when there is no conversation.</summary>
    public IReadOnlyList<MailSummary> Thread { get; internal set; } = [summary];

    public bool HasThread => Thread.Count > 1;

    // Where this mail sits in its conversation, oldest first.
    private int ThreadIndex => Thread.ToList().FindIndex(m => MailViewModel.Key(m) == MailViewModel.Key(Summary));

    /// <summary>"2 of 3", between the arrows on the Cc line.</summary>
    public string ThreadPosition => $"{Math.Max(0, ThreadIndex) + 1} of {Thread.Count}";

    public string ThreadTip => $"{Thread.Count} mails in this conversation. The arrows open the one before or after.";

    public bool CanGoOlder => ThreadIndex > 0;
    public bool CanGoNewer => ThreadIndex >= 0 && ThreadIndex < Thread.Count - 1;

    /// <summary>Opens the mail before this one in the conversation.</summary>
    [RelayCommand]
    private Task Older() => CanGoOlder ? owner.ShowInThread(Thread[ThreadIndex - 1], account, Thread) : Task.CompletedTask;

    /// <summary>Opens the mail after this one in the conversation.</summary>
    [RelayCommand]
    private Task Newer() => CanGoNewer ? owner.ShowInThread(Thread[ThreadIndex + 1], account, Thread) : Task.CompletedTask;

    public ObservableCollection<AttachmentViewModel> Attachments { get; } = [];
    public bool HasAttachments => Attachments.Count > 0;

    /// <summary>The button beside Reply: "1 file", "3 files". A click drops the files down.</summary>
    public string FilesText => Attachments.Count == 1 ? "1 file" : $"{Attachments.Count} files";

    /// <summary>"Mobilodge - Professional Photo.png, 3,0 MB", the button's tip.</summary>
    public string FilesTip => string.Join(", ", Attachments.Select(a => $"{a.Name} {a.Size}"));

    /// <summary>To and Cc under the sender; hidden, the sender's line stays short.</summary>
    public bool ShowRecipients => services.Settings.MailView.ShowRecipients;

    public string RecipientsToggleText => ShowRecipients ? "Hide details" : "Details";

    [RelayCommand]
    private void ToggleRecipients()
    {
        services.Settings.MailView = services.Settings.MailView with { ShowRecipients = !ShowRecipients };
        OnPropertyChanged(nameof(ShowRecipients));
        OnPropertyChanged(nameof(RecipientsToggleText));
    }

    // Who the heading names: the sender, or on a mail sent from one of these mailboxes, who it went to.
    private Webignite.Core.Mail.MailWho.Who Who => field ??= Webignite.Core.Mail.MailWho.For(Summary, [.. owner.Accounts.Select(a => a.Address)]);

    /// <summary>
    /// The sender's name ("To Leon" on a mail sent from here), then their address apart, so a long address trims
    /// instead of wrapping.
    /// </summary>
    public string FromName => Who.Name;
    public string FromAddress => Who.Person is { Name.Length: > 0, Address: var a } ? a : "";

    private (SenderChip? Client, SenderChip? Person)? chips;

    private (SenderChip? Client, SenderChip? Person) Chips => chips ??= MakeChips();

    private (SenderChip?, SenderChip?) MakeChips()
    {
        // On a sent mail, the client and person it went to.
        var address = Who.Person?.Address;
        if (string.IsNullOrWhiteSpace(address))
            return (null, null);
        var client = Webignite.Core.Mail.ClientMail.For(services.Clients.List(), address);
        var person = Webignite.Core.Clients.ContactRules.WithEmail(services.Contacts.List(), address);
        return (client is null ? null : new SenderChip(client.Name, $"Open {client.Name}", () => services.Go.Client(client)),
            person is null ? null : new SenderChip(person.Name, $"Open {person.Name} in Contacts", () => services.Go.Person(person.Id)));
    }

    /// <summary>The sender's client (on a sent mail, who it went to), as a small chip that opens the client; null when they aren't one.</summary>
    public SenderChip? ClientChip => Chips.Client;

    /// <summary>The sender in Contacts, as a small chip that opens them; null when they aren't in Contacts.</summary>
    public SenderChip? PersonChip => Chips.Person;

    /// <summary>There is a client or contact to show, so the arrow that folds them away shows too.</summary>
    public bool HasChips => ClientChip is not null || PersonChip is not null;

    /// <summary>The client and contact are folded away to the side, leaving only the arrow; the same for every mail.</summary>
    public bool ChipsFolded => services.Settings.MailView.SenderFolded;

    public bool ShowsChips => HasChips && !ChipsFolded;

    /// <summary>"Show Karoo Coffee and Sam Botha" while folded, so what is hidden can still be seen by resting on the arrow.</summary>
    public string ChipsTip => (ChipsFolded ? "Show " : "Fold away ")
        + string.Join(" and ", new[] { ClientChip?.Label, PersonChip?.Label }.OfType<string>());

    [RelayCommand]
    private void ToggleChips()
    {
        services.Settings.MailView = services.Settings.MailView with { SenderFolded = !ChipsFolded };
        OnPropertyChanged(nameof(ChipsFolded));
        OnPropertyChanged(nameof(ShowsChips));
        OnPropertyChanged(nameof(ChipsTip));
    }

    /// <summary>What to remember about the sender, from their notes in Contacts ("Notes on Sam: Takes coffee black"); null when none.</summary>
    public string? NotesHint => notesHint ??= Webignite.Core.Clients.ContactRules.WithEmail(services.Contacts.List(), Summary.From?.Address) is { } person
        ? Webignite.Core.Clients.PeopleNotes.Hint(person) ?? "" : "";

    /// <summary>The hint to show, null when there is none so nothing is built.</summary>
    public string? NotesCard => NotesHint is { Length: > 0 } hint ? hint : null;

    private string? notesHint;

    /// <summary>The client the sender belongs to, whose folder an attachment can be saved in.</summary>
    internal string? ClientFolder()
    {
        if (Webignite.Core.Mail.ClientMail.For(services.Clients.List(), Summary.From?.Address) is not { } client)
            return null;
        var match = Files.FolderOffers.Of(services, client);
        return match.Fit == Webignite.Core.Files.ClientFolders.Fit.Sure && match.Folder is { } folder && Directory.Exists(folder) ? folder : null;
    }

    internal AppServices Services => services;
    internal MailViewModel Owner => owner;

    [ObservableProperty] public partial string Html { get; set; } = "";
    [ObservableProperty] public partial bool IsLoading { get; set; } = true;
    [ObservableProperty] public partial string Problem { get; set; } = "";
    [ObservableProperty] public partial bool CanShowImages { get; set; }

    /// <summary>Whether pictures from the internet were asked for on the mail shown now.</summary>
    public bool ImagesAllowed { get; private set; }
    [ObservableProperty] public partial string DraftedBy { get; set; } = "";

    public bool HasDraftedBy => DraftedBy.Length > 0;
    partial void OnDraftedByChanged(string value) => OnPropertyChanged(nameof(HasDraftedBy));
    [ObservableProperty] public partial string AttachmentMessage { get; set; } = "";

    public bool HasProblem => Problem.Length > 0;
    public bool HasAttachmentMessage => AttachmentMessage.Length > 0;

    partial void OnProblemChanged(string value) => OnPropertyChanged(nameof(HasProblem));
    partial void OnAttachmentMessageChanged(string value) => OnPropertyChanged(nameof(HasAttachmentMessage));

    public async Task Load()
    {
        IsLoading = true;
        try
        {
            mime = await services.Mail.GetMessageAsync(account, Summary.Folder, Summary.Uid);
            Show(allowImages: false);
            OnPropertyChanged(nameof(CanWrite));
        }
        catch (MailException e)
        {
            Problem = e is MailUnreadableException ? e.Message : e.Message + " Mail opened before can still be read without internet.";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Show(bool allowImages)
    {
        if (mime is null)
            return;
        var body = MailReader.Read(mime, allowImages, forViewer: true);
        ImagesAllowed = allowImages;
        Html = MailStyle.Wrap(body.Html ?? "");
        CanShowImages = body.HasRemoteImages && !allowImages;
        DraftedBy = body.DraftedBy is { Length: > 0 } who ? $"{who} drafted this. Read it through before you send it." : "";
        RepliesElsewhere = body.RepliesElsewhere is { } elsewhere
            ? $"Replies to this mail go to {elsewhere}, not the sender's own address. Check it's right before you answer." : "";
        FindMeeting(body);
        Attachments.Clear();
        foreach (var attachment in body.Attachments)
            Attachments.Add(new AttachmentViewModel(attachment, this));
        OnPropertyChanged(nameof(HasAttachments));
        OnPropertyChanged(nameof(FilesText));
        OnPropertyChanged(nameof(FilesTip));
    }

    /// <summary>Pictures from the internet stay off until asked for, so senders can't tell when you read their mail.</summary>
    [RelayCommand]
    private void ShowImages() => Show(allowImages: true);

    /// <summary>Called when the open mail's marks or categories change.</summary>
    internal void Update(MailSummary updated)
    {
        Summary = updated;
        OnPropertyChanged(nameof(IsImportant));
        RefreshCategories();
    }

    /// <summary>Mail in the open conversation moved to another folder: the reader goes on with it there.</summary>
    internal void Follow(IReadOnlyDictionary<(string, string, uint), MailSummary> moved)
    {
        Thread = [.. Thread.Select(m => moved.GetValueOrDefault(MailViewModel.Key(m), m))];
        if (moved.TryGetValue(MailViewModel.Key(Summary), out var now))
            Update(now);
    }

    internal void RefreshCategories()
    {
        OnPropertyChanged(nameof(Categories));
        OnPropertyChanged(nameof(HasCategories));
    }

    [RelayCommand]
    private void Reply() => Write(all: false);

    /// <summary>Opens a reply, for Focus. False when another mail is being written.</summary>
    internal bool StartReply() => Write(all: false);

    [RelayCommand]
    private void ReplyAll() => Write(all: true);

    /// <summary>
    /// The mail asks for replies at another address than the sender's: kept off the header as a small mark, and said
    /// in full on the reply when Reply or Reply all opens it, which is when it matters.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRepliesElsewhere))]
    public partial string RepliesElsewhere { get; private set; } = "";

    public bool HasRepliesElsewhere => RepliesElsewhere.Length > 0;

    private bool Write(bool all)
    {
        if (mime is null)
            return false;
        var mine = owner.Accounts.Select(a => a.Address).ToList();
        if (!owner.Compose(MailComposer.Reply(mime, account, mine, all), source: null, answering: Summary))
            return false;
        if (HasRepliesElsewhere && owner.Composer is { } reply)
            reply.Message = RepliesElsewhere;
        return true;
    }

    [RelayCommand]
    private void Forward()
    {
        if (mime is not null)
            owner.Compose(MailComposer.Forward(mime, account), source: mime);
    }

    /// <summary>Forwards the mail to one person with a short note on top, opened to check and send (Focus's Delegate). False when it can't open.</summary>
    internal bool ForwardTo(MailPerson to, string note) =>
        mime is not null && owner.Compose(MailComposer.Forward(mime, account) with { To = [to], Body = note }, source: mime);

    /// <summary>The task just made from a mail, with its due date to change.</summary>
    public MailTaskPart TaskPart => owner.TaskPart;

    /// <summary>The page's summary of the conversation, for the panel above the mail.</summary>
    public MailSummaryPart SummaryPart => owner.SummaryPart;

    /// <summary>A conversation long enough to be worth a summary (three mails or more).</summary>
    public bool CanSummarise => ThreadSummaries.WorthIt(Thread.Count);

    /// <summary>A reply, forward or draft couldn't open because another mail is being written in its own window.</summary>
    [ObservableProperty] public partial bool WritingElsewhere { get; private set; }

    public const string WritingElsewhereText = "Another mail is being written. Send or close it first, then try again.";

    internal void SayWritingElsewhere() => WritingElsewhere = true;

    internal void ClearWritingElsewhere() => WritingElsewhere = false;

    /// <summary>Brings the mail being written to the front.</summary>
    [RelayCommand]
    private void ShowWriting() => owner.ShowWriting();

    [RelayCommand]
    private void EditDraft()
    {
        if (mime is null)
            return;
        // Already open in the editor: that one comes to the front rather than a second copy.
        if (owner.Composer?.Edits(account.Id, Summary.Uid) == true)
        {
            owner.ShowWriting();
            return;
        }
        // A send set for it is only taken off once the editor has opened it (it refuses while another mail is being written).
        if (owner.Compose(MailComposer.FromDraft(mime, account, Summary.Uid), source: mime))
            owner.SendingPart.EditorOpened(account.Id, Summary.Uid);
    }

    /// <summary>The send set for this draft, if it is one waiting to go later.</summary>
    public ScheduledSend? Scheduled => IsDraft ? SendLater.For(services.Settings.SendLater.Scheduled, account.Id, Summary.Uid) : null;
    public bool IsScheduled => Scheduled is not null;
    public string ScheduledText => Scheduled is { } s ? $"Set to send {SendLater.When(s.SendAt, DateTimeOffset.Now)}. Editing it takes it off, so set the time again when you send." : "";

    [RelayCommand]
    private void DontSend()
    {
        owner.SendingPart.Unschedule(account.Id, Summary.Uid);
        OnPropertyChanged(nameof(Scheduled));
        OnPropertyChanged(nameof(IsScheduled));
        OnPropertyChanged(nameof(ScheduledText));
    }

    [RelayCommand]
    private void SaveAll()
    {
        var problems = new List<string>();
        var saved = 0;
        foreach (var attachment in Attachments)
            if (attachment.SaveToDownloads() is not null)
                saved++;
            else
                problems.Add(AttachmentMessage);
        AttachmentMessage = string.Join(" ", [.. problems.Where(p => p.Length > 0), .. saved == 0 ? (string[])[] : [$"Saved {saved} file{(saved == 1 ? "" : "s")} to Downloads."]]);
    }

    internal bool Copy(MailAttachment attachment, Stream into)
    {
        if (mime is null)
            return false;
        MailReader.SaveAttachment(mime, attachment.Index, into);
        return true;
    }

    internal string? Save(MailAttachment attachment, string folder, string? name = null)
    {
        if (mime is null)
            return null;
        var path = name is null ? UniquePath(folder, attachment.FileName) : Path.Combine(folder, name);
        using (var file = File.Create(path))
            MailReader.SaveAttachment(mime, attachment.Index, file);
        Webignite.Desktop.Files.InternetMark.Add(path);
        return path;
    }

    internal void Said(string message) => AttachmentMessage = message;

    /// <summary>The attachment shown in the reading pane in place of the mail, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPreviewing), nameof(IsNotPreviewing))]
    public partial AttachmentPreviewViewModel? Preview { get; set; }

    partial void OnPreviewChanged(AttachmentPreviewViewModel? oldValue, AttachmentPreviewViewModel? newValue) => oldValue?.Free();

    /// <summary>Closes an open preview, e.g. when another mail is opened in its place.</summary>
    internal void ClosePreview() => Preview = null;

    public bool IsPreviewing => Preview is not null;
    public bool IsNotPreviewing => Preview is null;

    internal async Task ShowPreview(AttachmentViewModel row, MailAttachment attachment)
    {
        if (mime is null)
            return;
        using var buffer = new MemoryStream();
        MailReader.SaveAttachment(mime, attachment.Index, buffer);
        var preview = new AttachmentPreviewViewModel(row, () => Preview = null);
        Preview = preview;
        await preview.Load(buffer.ToArray(), row.PreviewKind);
    }

    private static string UniquePath(string folder, string fileName)
    {
        var path = Path.Combine(folder, fileName);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(folder, $"{stem} ({i}){extension}");
        return path;
    }
}

public partial class AttachmentViewModel(MailAttachment attachment, MailReaderViewModel reader) : ViewModelBase
{
    public string Name => attachment.FileName;
    public string Size => FormatSize(attachment.Size);
    public bool IsPdf => Webignite.Core.Files.FileKinds.IsPdf(Name);

    /// <summary>A click on the attachment: shown here when it can be, otherwise opened in its program.</summary>
    [RelayCommand]
    private Task Activate()
    {
        if (CanPreview)
            return reader.ShowPreview(this, attachment);
        Open();
        return Task.CompletedTask;
    }

    /// <summary>Saved where you choose, in the app's own Save box.</summary>
    [RelayCommand]
    private async Task SaveAs()
    {
        if (reader.Owner.AskSaveFile is not { } ask || await ask(Name) is not { } path)
            return;
        try
        {
            if (reader.Save(attachment, Path.GetDirectoryName(path)!, Path.GetFileName(path)) is { } saved)
                reader.Said($"Saved {Path.GetFileName(saved)}.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            reader.Said($"Couldn't save {Name}: {e.Message}");
        }
    }

    /// <summary>Saved straight into the sender's client folder, when the sender is a client with one.</summary>
    public bool CanSaveToClient => reader.ClientFolder() is not null;

    [RelayCommand]
    private void SaveToClient()
    {
        if (reader.ClientFolder() is not { } folder)
            return;
        try
        {
            if (reader.Save(attachment, folder) is { } path)
            {
                reader.Said($"Saved in the client's folder as {Path.GetFileName(path)}.");
                reader.Services.Go.ShowFile(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            reader.Said($"Couldn't save {Name}: {e.Message}");
        }
    }

    /// <summary>A PDF straight into the PDF tools, to sign it, fill it in or take pages out.</summary>
    [RelayCommand]
    private void OpenInPdfTools()
    {
        using var buffer = new MemoryStream();
        if (reader.Copy(attachment, buffer))
            reader.Services.Go.Pdf(Name, buffer.ToArray());
    }

    private (string Name, byte[] Data)? Bytes()
    {
        using var buffer = new MemoryStream();
        return reader.Copy(attachment, buffer) ? (Name, buffer.ToArray()) : null;
    }

    /// <summary>
    /// The attachment's right-click menu, made when asked for: show or open it, save it, and keep it as the receipt
    /// for a card spend from around the mail's day (<see cref="ReceiptKeeping"/>).
    /// </summary>
    public IReadOnlyList<MenuLine> Menu()
    {
        var lines = new List<MenuLine>();
        if (CanPreview)
            lines.Add(new("Show it here", () => PreviewCommand.Execute(null)));
        lines.Add(new("Open in its program", Open));
        if (IsPdf)
            lines.Add(new("Open in the PDF tools", OpenInPdfTools));
        lines.Add(MenuLine.Separator);
        lines.Add(new("Save to Downloads", Save));
        lines.Add(new("Save as…", () => SaveAsCommand.Execute(null)));
        if (CanSaveToClient)
            lines.Add(new("Save in the client's folder", SaveToClient));
        lines.Add(MenuLine.Separator);
        lines.Add(ReceiptKeeping.Menu(reader.Services, DateOnly.FromDateTime(reader.Summary.Date.LocalDateTime), Bytes));
        return lines;
    }

    /// <summary>PDFs and pictures open inside the app; everything else in another program.</summary>
    public PreviewKind PreviewKind => AttachmentPreview.Kind(attachment.FileName, attachment.ContentType, attachment.Size);
    public bool CanPreview => PreviewKind != PreviewKind.None;

    [RelayCommand]
    private Task Preview() => reader.ShowPreview(this, attachment);

    public static string FormatSize(long size) => size switch
    {
        < 1024 => $"{size} B",
        < 1024 * 1024 => $"{size / 1024.0:0} KB",
        _ => $"{size / 1024.0 / 1024.0:0.0} MB",
    };

    internal string? SaveToDownloads()
    {
        try
        {
            return reader.Save(attachment, AppServices.DownloadsFolder());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            reader.Said($"Couldn't save {Name}: {e.Message}");
            return null;
        }
    }

    [RelayCommand]
    private void Save()
    {
        if (SaveToDownloads() is { } path)
            reader.Said($"Saved to Downloads as {Path.GetFileName(path)}.");
    }

    [RelayCommand]
    private void Open()
    {
        if (AttachmentPreview.IsProgram(Name))
        {
            if (SaveToDownloads() is { } saved)
                reader.Said($"{Path.GetFileName(saved)} is a program, so it was saved to Downloads but not opened. Only run it if you trust the sender.");
            return;
        }
        try
        {
            var folder = Webignite.Services.TemporaryFiles.ForOpening(Path.GetTempPath(), pdf: false);
            if (reader.Save(attachment, folder) is not { } path)
                return;
            if (Webignite.Core.Files.FileKinds.IsPicture(path))
                reader.Services.Go.Picture(path); // Ignis's own viewer
            else
                AppServices.OpenFile(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            reader.Said($"Couldn't open {Name}: {e.Message}");
        }
    }
}

/// <summary>
/// The base look for mail bodies, so plain mail reads in the app's own font and size. Mail always sits on the
/// Paper colour (white, or off-white in the dark looks), so the dark text here is the light palette's Text on purpose.
/// </summary>
public static class MailStyle
{
    public static string Wrap(string html) =>
        "<div style=\"font-family: 'Segoe UI', Inter, Arial, sans-serif; font-size: 10.5pt; color: #1F2A26;\">" + html + "</div>";
}

/// <summary>A small chip beside the sender in the reader: their client, or them in Contacts. Click to open it.</summary>
public sealed partial class SenderChip(string label, string tip, Action open)
{
    public string Label => label;
    public string Tip => tip;

    [RelayCommand]
    private void Open() => open();
}
