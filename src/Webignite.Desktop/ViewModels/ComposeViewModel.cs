using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Core.Writing;
using Webignite.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Writing a mail, a reply or a forward. Nothing leaves until Send is pressed. Drafts are kept in the
/// mailbox's Drafts folder on the server, so they also show on your phone and other mail programs.
/// </summary>
public partial class ComposeViewModel : ViewModelBase
{
    private readonly AppServices services;
    private readonly MailViewModel owner;
    private readonly OutgoingMail start;
    private readonly byte[]? source;
    private readonly MailSummary? answering;
    private uint? draftUid;

    /// <summary>The mailbox <see cref="draftUid"/> is in, so a draft moved to another mailbox is removed from the right one.</summary>
    private string draftAccountId;
    private string savedState;

    private readonly Func<IReadOnlyList<MailPerson>, Task>? afterSent;
    private readonly Func<OutgoingMail, Task<OutgoingMail>>? beforeSend;

    public ComposeViewModel(AppServices services, MailViewModel owner, IReadOnlyList<MailAccount> accounts, OutgoingMail mail,
        byte[]? source = null, MailSummary? answering = null, Func<IReadOnlyList<MailPerson>, Task>? afterSent = null,
        Func<OutgoingMail, Task<OutgoingMail>>? beforeSend = null)
    {
        this.afterSent = afterSent;
        this.beforeSend = beforeSend;
        this.services = services;
        this.owner = owner;
        this.source = source;
        this.answering = answering;
        start = mail;
        draftUid = mail.DraftUid;
        draftAccountId = mail.AccountId;
        Accounts = accounts;
        From = accounts.FirstOrDefault(a => a.Id == mail.AccountId) ?? accounts[0];
        To = Recipients.Format(mail.To);
        Cc = Recipients.Format(mail.Cc);
        Bcc = Recipients.Format(mail.Bcc);
        ReplyTo = Recipients.Format(mail.ReplyTo);
        // Cc, Bcc and Reply-To each open on their own, only when they hold someone or are clicked.
        ShowCc = mail.Cc.Count > 0;
        ShowBcc = mail.Bcc.Count > 0;
        ShowReplyTo = mail.ReplyTo.Count > 0;
        Subject = mail.Subject;
        Document = Writing(mail, From);
        foreach (var attachment in mail.Attachments)
            Attachments.Add(new ComposeAttachmentViewModel(attachment, this));
        FilesOpen = !CanFoldFiles;
        QuoteHtml = mail.Quote is { } quote
            ? MailStyle.Wrap("<div style=\"color:#5F6B66\">" + System.Net.WebUtility.HtmlEncode(quote.Header).Replace("\n", "<br>") + "</div>"
                + (quote.Html ?? MailHtml.FromText(quote.Text)))
            : "";
        Heading = mail.DraftUid is not null ? "Draft"
            : mail.Quote is { IsForward: true } ? "Forward"
            : mail.Quote is not null ? "Reply"
            : "New mail";
        DraftedBy = mail.DraftedBy is { Length: > 0 } who ? who : null;
        savedState = State();
        MarkOpen(null, null);
        // Names on the chips are a help: if Contacts can't be read, the addresses show instead.
        LoadNamesAsync().Forget("Reading names for the address boxes");
    }

    /// <summary>Claude or ChatGPT, when one of them drafted this mail; shown above it.</summary>
    public string? DraftedBy { get; }

    public bool HasDraftedBy => DraftedBy is not null;
    public string DraftedByText => $"Drafted by {DraftedBy}. Read it through and change anything before you send it.";

    private readonly DateTimeOffset opened = DateTimeOffset.UtcNow;
    private readonly HashSet<uint> toldAbout = [];
    private bool left;

    /// <summary>
    /// Keeps the list of drafts open in a mail being written (<see cref="DraftsOpen"/>) right, so Claude or ChatGPT
    /// saving the same mail again leaves this one alone.
    /// </summary>
    private void MarkOpen(string? wasAccount, uint? wasUid)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;
            var open = services.Store.GetSetting<List<DraftOpen>>(DraftsOpen.SettingName) ?? [];
            var next = wasUid is { } was ? DraftsOpen.Without(open, wasAccount ?? draftAccountId, was) : DraftsOpen.Fresh(open, now);
            if (!left && draftUid is { } uid)
                next = DraftsOpen.With(next, new DraftOpen(draftAccountId, uid, now), now);
            if (next.Count != open.Count || !next.SequenceEqual(open))
                services.Store.SetSetting(DraftsOpen.SettingName, next.ToList());
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException)
        {
            Webignite.Data.AppLog.Write("Noting a draft as open", e);
        }
    }

    /// <summary>Whether this is that draft, opened for editing.</summary>
    internal bool Edits(string accountId, uint uid) => draftUid == uid && draftAccountId == accountId;

    /// <summary>Called when this mail is sent, saved and closed, or thrown away: its draft is no longer open here.</summary>
    internal void Left()
    {
        if (left)
            return;
        left = true;
        MarkOpen(draftAccountId, draftUid);
    }

    /// <summary>
    /// After Claude or ChatGPT saved mail: when one of them saved this same mail again while it is open here, says so.
    /// Theirs is in Drafts beside this one, and nothing here changes.
    /// </summary>
    internal void LookForNewerVersion()
    {
        if (DraftedBy is null || left)
            return;
        var drafts = services.Store.ListMailFolders(draftAccountId).FirstOrDefault(f => f.Role == FolderRole.Drafts);
        if (drafts is null)
            return;
        var newer = AssistantMail.SameDraft(services.Store.ListMailSummaries(draftAccountId, drafts.Path), start)
            .FirstOrDefault(d => d.Uid != draftUid && d.Date >= opened.AddMinutes(-1) && !toldAbout.Contains(d.Uid));
        if (newer is null)
            return;
        toldAbout.Add(newer.Uid);
        var who = services.Store.GetMailBody(draftAccountId, drafts.Path, newer.Uid) is { } bytes
            ? MailReader.Parse(bytes).Headers[MailComposer.DraftedByHeader] : null;
        Say($"{(string.IsNullOrWhiteSpace(who) ? DraftedBy : who)} saved a newer version of this mail in Drafts. This one stays as you have it.", false);
    }

    public IReadOnlyList<MailAccount> Accounts { get; }
    /// <summary>A quote or invoice mail always goes from the invoice mailbox, so there's no picking another.</summary>
    public bool ManyAccounts => Accounts.Count > 1 && afterSent is null;
    public string Heading { get; }
    public ObservableCollection<ComposeAttachmentViewModel> Attachments { get; } = [];
    public bool HasAttachments => Attachments.Count > 0;

    private const int FilesAlwaysShown = 2; // they fit on the line beside Attach files

    /// <summary>
    /// The attached files are listed. A mail opened with more than fit on one line starts with them folded to a line, so
    /// the writing gets the room; files added while writing leave it as the person has it.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFiles), nameof(ShowFileNames))]
    public partial bool FilesOpen { get; set; } = true;

    public bool CanFoldFiles => Attachments.Count > FilesAlwaysShown;
    public bool ShowFiles => HasAttachments && (FilesOpen || !CanFoldFiles);
    public bool ShowFileNames => CanFoldFiles && !FilesOpen;

    /// <summary>"6 files, 91 KB", the line the files fold to.</summary>
    public string FilesLine => $"{Attachments.Count} files, {AttachmentViewModel.FormatSize(Attachments.Sum(a => a.Attachment.Size))}";
    public string FileNames => string.Join(", ", Attachments.Select(a => a.Name));
    public string FileNamesTip => string.Join("\n", Attachments.Select(a => $"{a.Name}  {a.Size}"));

    [RelayCommand]
    private void ToggleFiles() => FilesOpen = !FilesOpen;

    private void FilesChanged()
    {
        OnPropertyChanged(nameof(HasAttachments));
        OnPropertyChanged(nameof(CanFoldFiles));
        OnPropertyChanged(nameof(ShowFiles));
        OnPropertyChanged(nameof(ShowFileNames));
        OnPropertyChanged(nameof(FilesLine));
        OnPropertyChanged(nameof(FileNames));
        OnPropertyChanged(nameof(FileNamesTip));
    }

    public string QuoteHtml { get; }
    public bool HasQuote => QuoteHtml.Length > 0;

    [ObservableProperty] public partial MailAccount From { get; set; }
    [ObservableProperty] public partial string To { get; set; } = "";
    [ObservableProperty] public partial string Cc { get; set; } = "";
    [ObservableProperty] public partial string Bcc { get; set; } = "";
    [ObservableProperty] public partial string ReplyTo { get; set; } = "";
    [ObservableProperty] public partial bool ShowCc { get; set; }
    [ObservableProperty] public partial bool ShowBcc { get; set; }
    [ObservableProperty] public partial bool ShowReplyTo { get; set; }

    /// <summary>Asks the page to put the caret in a field just opened: "cc", "bcc" or "replyto".</summary>
    public event Action<string>? FieldOpened;
    [ObservableProperty] public partial string Subject { get; set; } = "";

    /// <summary>What is being written, signature included. The editor changes it in place and bumps <see cref="BodyRevision"/>.</summary>
    [ObservableProperty] public partial RichDocument Document { get; set; }

    [ObservableProperty] public partial int BodyRevision { get; set; }

    /// <summary>The writing as plain text, for checks such as a mentioned attachment.</summary>
    public string Body => RichText.ToText(Document);
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownQuoteHtml))]
    public partial bool ShowQuote { get; set; }

    /// <summary>
    /// The earlier message for the viewer, only once it's asked for. Folded away the viewer gets nothing, so a draft
    /// with an earlier message opens with no HTML being laid out or drawn under it (a draft window on Windows stopped
    /// redrawing when it was).
    /// </summary>
    public string ShownQuoteHtml => ShowQuote ? QuoteHtml : "";
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool MessageIsProblem { get; set; }
    [ObservableProperty] public partial bool IsWorking { get; set; }
    [ObservableProperty] public partial bool AskingAboutAttachment { get; set; }
    [ObservableProperty] public partial bool AskingToDiscard { get; set; }

    public bool HasMessage => Message.Length > 0;

    partial void OnMessageChanged(string value) => OnPropertyChanged(nameof(HasMessage));

    /// <summary>
    /// The writing a mail opens with: a draft written here comes back as it was; anything else is its text. Every
    /// mail, a reply or a draft an assistant wrote included, gets the mailbox's signature right after the writing
    /// when it doesn't carry it already.
    /// </summary>
    private static RichDocument Writing(OutgoingMail mail, MailAccount from)
    {
        if (mail.Html is null && mail.DraftUid is null)
            return RichText.Starting(mail.Body, Signature(from));
        RichDocument writing;
        if (mail.Html is { } html)
        {
            var images = mail.Images.ToDictionary(i => "cid:" + i.ContentId, i => (i.Data, i.ContentType));
            writing = RichHtml.Read(html, src => images.TryGetValue(src, out var found) ? found : RichHtml.DataAddress(src));
        }
        else
            writing = RichText.FromText(mail.Body);
        RichText.AddSignatureIfMissing(writing, Signature(from));
        return writing;
    }

    private static IReadOnlyList<Block> Signature(MailAccount account) =>
        RichText.Signature(account.Signature, account.SignatureImage, account.SignatureImageType);

    /// <summary>Switching mailbox swaps the signature too, wherever it sits; an untouched new mail just gets the new one.</summary>
    partial void OnFromChanged(MailAccount oldValue, MailAccount newValue)
    {
        if (oldValue is null || Document is null)
            return;
        var writing = Document.Clone();
        if (!RichEditing.SwapSignature(writing, Signature(newValue)))
        {
            if (!writing.IsBlank)
                return;
            writing = RichText.Starting(null, Signature(newValue));
        }
        Document = writing;
    }

    partial void OnBodyRevisionChanged(int value) => OnPropertyChanged(nameof(HasChanges));

    /// <summary>Whether anything has changed since it was opened or last saved.</summary>
    public bool HasChanges => State() != savedState;

    private string State() => string.Join('\u0001', From.Id, Recipients.Key(To), Recipients.Key(Cc), Recipients.Key(Bcc), Recipients.Key(ReplyTo), Subject, RichHtml.Write(Document, PictureId),
        string.Join('|', Attachments.Select(a => $"{a.Name}/{a.Attachment.Size}/{a.Attachment.FilePath}")));

    // The same picture keeps the same id through undo and copies, which share its bytes.
    private static readonly ConditionalWeakTable<byte[], string> PictureIds = new();

    private static string PictureId(PictureBlock picture) =>
        "cid:" + PictureIds.GetValue(picture.Data, _ => $"picture{Guid.NewGuid():N}@webignite");

    public void AddFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            var info = new FileInfo(path);
            if (!info.Exists || Attachments.Any(a => a.Attachment.FilePath == path))
                continue;
            Attachments.Add(new ComposeAttachmentViewModel(new OutgoingAttachment(info.Name, info.Length, FilePath: path), this));
        }
        AskingAboutAttachment = false;
        FilesChanged();
    }

    internal void Remove(ComposeAttachmentViewModel attachment)
    {
        Attachments.Remove(attachment);
        FilesChanged();
    }

    [RelayCommand]
    private void OpenCc()
    {
        ShowCc = true;
        FieldOpened?.Invoke("cc");
    }

    [RelayCommand]
    private void OpenBcc()
    {
        ShowBcc = true;
        FieldOpened?.Invoke("bcc");
    }

    [RelayCommand]
    private void OpenReplyTo()
    {
        ShowReplyTo = true;
        FieldOpened?.Invoke("replyto");
    }

    [RelayCommand]
    private void ToggleQuote() => ShowQuote = !ShowQuote;

    private (OutgoingMail Mail, IReadOnlyList<string> Bad) Current()
    {
        var to = Recipients.Parse(To);
        var cc = Recipients.Parse(Cc);
        var bcc = Recipients.Parse(Bcc);
        var replyTo = Recipients.Parse(ReplyTo);
        var pictures = Document.Blocks.OfType<PictureBlock>().GroupBy(p => PictureId(p)).Select(g => g.First());
        var mail = start with
        {
            AccountId = From.Id,
            To = to.People,
            Cc = cc.People,
            Bcc = bcc.People,
            ReplyTo = replyTo.People,
            Subject = Subject,
            Body = Body,
            Html = RichHtml.Write(Document, PictureId),
            Images = pictures.Select(p => new InlineImage(PictureId(p)[4..], p.Data, p.ContentType)).ToList(),
            Attachments = Attachments.Select(a => a.Attachment).ToList(),
            DraftUid = draftUid,
        };
        return (mail, [.. to.Bad, .. cc.Bad, .. bcc.Bad, .. replyTo.Bad]);
    }

    [RelayCommand]
    private Task Send()
    {
        laterAsked = null;
        return SendNow(checkAttachment: true);
    }

    /// <summary>"Send without": the mail goes as it was asked to, now or at the time picked for it.</summary>
    [RelayCommand]
    private Task SendAnyway()
    {
        if (laterAsked is not { } when)
            return SendNow(checkAttachment: false);
        laterAsked = null;
        return SendAt(when, checkAttachment: false);
    }

    [RelayCommand]
    private void AddAttachmentFirst()
    {
        laterAsked = null;
        AskingAboutAttachment = false;
    }

    /// <summary>Checks the mail, then hands it to the Mail page, which sends it after a few seconds unless Undo is clicked.</summary>
    private Task SendNow(bool checkAttachment)
    {
        if (IsWorking || Ready(checkAttachment) is not { } mail)
            return Task.CompletedTask;
        MayHaveGone = false;
        onItsWay = services.OnTheirWay.Keep(From, mail, source);
        owner.SendingPart.QueueSend(this, Recipients.Short(mail.To.Concat(mail.Cc).Concat(mail.Bcc).ToList()), () => Deliver(mail));
        return Task.CompletedTask;
    }

    /// <summary>The mail as it stands when it is fit to send, else null with the problem shown or the attachment question asked.</summary>
    private OutgoingMail? Ready(bool checkAttachment)
    {
        var (mail, bad) = Current();
        var problems = OutgoingRules.CheckForSending(mail, bad).ToList();
        if (mail.Attachments.FirstOrDefault(a => a.FilePath is not null && !File.Exists(a.FilePath)) is { } missing)
            problems.Add($"{missing.FileName} is no longer on this PC.");
        if (problems.Count > 0)
        {
            Say(string.Join(" ", problems), true);
            return null;
        }
        if (checkAttachment && OutgoingRules.MentionsMissingAttachment(mail))
        {
            AskingAboutAttachment = true;
            return null;
        }
        AskingAboutAttachment = false;
        return string.IsNullOrWhiteSpace(mail.Subject) ? mail with { Subject = "" } : mail;
    }

    // The copy kept on this PC while the mail is on its way (MailsOnTheirWay).
    private string? onItsWay;

    /// <summary>The mail is in the editor again, not on its way: the copy kept meanwhile goes.</summary>
    internal void BackFromSending()
    {
        services.OnTheirWay.Ended(onItsWay);
        onItsWay = null;
    }

    /// <summary>The connection broke as the mail was handed over, so only the person can find out whether it went.</summary>
    [ObservableProperty] public partial bool MayHaveGone { get; private set; }

    private (OutgoingMail Mail, MimeKit.MimeMessage Message, MailAccount From)? maybeGone;

    /// <summary>"It did go": noted as any sent mail is, and a quote or invoice is marked as emailed. Nothing is sent.</summary>
    [RelayCommand]
    private async Task ItWent()
    {
        if (!MayHaveGone || IsWorking || maybeGone is not { } gone)
            return;
        IsWorking = true;
        try
        {
            From = gone.From; // the mailbox it went from, whatever was picked since
            await AfterGone(gone.Mail, gone.Message, await services.Mail.FileSentAsync(From, gone.Message, answering?.AccountId == From.Id ? answering : null, DraftHere));
            MayHaveGone = false;
        }
        finally
        {
            IsWorking = false;
        }
    }

    // A draft kept in another mailbox than the one the mail goes from is removed there once sent.
    private uint? DraftHere => draftAccountId == From.Id ? draftUid : null;

    // What follows once a mail has gone: its draft elsewhere, the address book, the nudge, and what is done with a quote or invoice.
    private async Task AfterGone(OutgoingMail mail, MimeKit.MimeMessage message, string? note)
    {
        BackFromSending();
        if (draftUid is { } elsewhere && DraftHere is null && Accounts.FirstOrDefault(a => a.Id == draftAccountId) is { } other)
        {
            try { await services.Mail.DeleteDraftAsync(other, elsewhere); }
            catch (MailException) { note = (note is null ? "" : note + " ") + $"Sent, but the draft is still in Drafts in {other.Address}."; }
        }
        services.RememberMailed([.. mail.To, .. mail.Cc, .. mail.Bcc]);
        RememberNudge(message.MessageId);
        if (afterSent is not null)
        {
            try
            {
                await afterSent([.. mail.To, .. mail.Cc]);
            }
            catch (Exception e) when (e is Webignite.Xero.XeroException or HttpRequestException or InvalidOperationException)
            {
                note = "Sent, but Xero wasn't told: " + e.Message + " Mark it as sent in Xero.";
            }
            catch (Exception e)
            {
                // The mail went: it must not come back as not sent, or it would be sent twice.
                Webignite.Data.AppLog.Write("Recording a mail that was sent", e);
                note = "Sent, but it couldn't be noted here: " + e.Message;
            }
        }
        owner.Sent(this, note ?? $"Sent to {Recipients.Format(mail.To.Concat(mail.Cc).Concat(mail.Bcc).Select(p => p with { Name = null }))}.");
    }

    /// <summary>Sends the mail now. When the server says no, the editor comes back with the reason.</summary>
    internal async Task Deliver(OutgoingMail mail)
    {
        if (services.IsDemo)
        {
            owner.SendingPart.Reopen(this, "Not sent: this is demo data, so nothing leaves the PC.");
            return;
        }
        IsWorking = true;
        Say("Sending…", false);
        var told = false;
        MimeKit.MimeMessage? message = null;
        try
        {
            if (beforeSend is not null)
            {
                try
                {
                    mail = await beforeSend(mail);
                    told = mail.ToldXeroSent;
                }
                catch (Exception e) when (e is Webignite.Xero.XeroException or HttpRequestException or InvalidOperationException or TaskCanceledException)
                {
                    owner.SendingPart.Reopen(this, "Not sent: " + e.Message);
                    return;
                }
            }
            message = MailComposer.Build(mail, From, source);
            var note = await services.Mail.SendAsync(From, message, answering?.AccountId == From.Id ? answering : null, DraftHere);
            await AfterGone(mail, message, note);
        }
        catch (MailMayHaveGoneException e) when (message is not null)
        {
            maybeGone = (mail, message, From);
            MayHaveGone = true;
            owner.SendingPart.Reopen(this, e.Message + " If it did go, click It did go.");
        }
        catch (MailException e)
        {
            owner.SendingPart.Reopen(this, "Not sent: " + e.Message + (told ? " Xero already shows it as sent, so send this mail again from here." : ""));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            owner.SendingPart.Reopen(this, "Not sent. Couldn't read an attachment: " + e.Message + (told ? " Xero already shows it as sent, so send this mail again from here." : ""));
        }
        catch (Exception e)
        {
            // Anything else: the mail must never just vanish, so it comes back with what went wrong.
            Webignite.Data.AppLog.Write("Sending a mail", e);
            owner.SendingPart.Reopen(this, "Not sent: " + e.Message + (told ? " Xero already shows it as sent, so send this mail again from here." : ""));
        }
        finally
        {
            IsWorking = false;
        }
    }

    /// <summary>Started from a mailbox on another page: it opens in a window of its own whatever the setting says, so that page stays.</summary>
    public bool Aside { get; init; }

    /// <summary>
    /// True when closing this editor would lose something: what was typed, or a quote, invoice, statement or chaser
    /// prepared for sending (its PDF and what happens in Xero once it goes), even before anything was typed.
    /// </summary>
    public bool HoldsWork => HasChanges || afterSent is not null || beforeSend is not null;

    /// <summary>Saves it to Drafts whether or not anything changed. True when it is there.</summary>
    internal async Task<bool> SaveToDraftsAsync()
    {
        await SaveDraft();
        return !MessageIsProblem && draftUid is not null;
    }

    /// <summary>Shows a problem in this editor's bar, e.g. why it came back unsent.</summary>
    internal void SayProblem(string text) => Say(text, true);

    [RelayCommand]
    private async Task SaveDraft()
    {
        if (IsWorking)
            return;
        IsWorking = true;
        Say("Saving the draft…", false);
        try
        {
            // What is saved is the mail as it is now: the editor stays open meanwhile, so what is typed while the
            // server is busy still counts as a change afterwards, as does another mailbox picked.
            var from = From;
            var saving = State();
            var (mail, _) = Current();
            var message = MailComposer.Build(mail, from, source);
            // Saved here, an assistant's draft still says who drafted it, and that it has been changed since, so
            // Claude or ChatGPT saving the same mail again doesn't replace it.
            if (DraftedBy is not null)
            {
                message.Headers.Add(MailComposer.DraftedByHeader, DraftedBy);
                message.Headers.Add(MailComposer.EditedHeader, "yes");
            }
            var previous = draftUid;
            // A draft moved to another mailbox is saved there first, then removed from the one it was in.
            var movedFrom = previous is not null && draftAccountId != from.Id ? Accounts.FirstOrDefault(a => a.Id == draftAccountId) : null;
            if (movedFrom is not null)
                previous = null;
            var replacedIn = draftAccountId;
            var replaced = draftUid;
            draftUid = await services.Mail.SaveDraftAsync(from, message, previous);
            draftAccountId = from.Id;
            draftMessageId = message.MessageId ?? "";
            MarkOpen(replacedIn, replaced);
            if (movedFrom is not null && replaced is { } left)
            {
                try { await services.Mail.DeleteDraftAsync(movedFrom, left); }
                catch (MailException e) { Webignite.Data.AppLog.Write("Removing a draft from the mailbox it moved out of", e); }
            }
            savedState = saving;
            // A quote, invoice, statement or chaser mail is only marked sent (and its PDF made fresh) when it goes
            // from this editor; sent later from Drafts it is an ordinary mail.
            Say(afterSent is not null || beforeSend is not null
                ? $"Draft saved in {from.Address} at {DateTime.Now:HH:mm}. Send it from here: sent later from Drafts, " + (services.UsesXero ? "Ignis and Xero won't" : "Ignis won't") + " know it went."
                : $"Draft saved in {from.Address} at {DateTime.Now:HH:mm}.", false);
            owner.DraftSaved(replacedIn, replaced);
        }
        catch (MailException e)
        {
            Say(e.Message, true);
        }
        catch (IOException e)
        {
            Say("Couldn't read an attachment: " + e.Message, true);
        }
        finally
        {
            IsWorking = false;
        }
    }

    [RelayCommand]
    private void Close()
    {
        if (HasChanges)
        {
            AskingToDiscard = true;
            return;
        }
        owner.CloseComposer(this);
    }

    [RelayCommand]
    private void KeepWriting() => AskingToDiscard = false;

    [RelayCommand]
    private void Discard() => owner.CloseComposer(this);

    [RelayCommand]
    private async Task SaveAndClose()
    {
        if (await KeepAsync())
            owner.CloseComposer(this);
        else if (!MessageIsProblem)
            Say("Still saving. Try again in a moment.", false);
    }

    /// <summary>
    /// Saves the draft when it has changes. True once everything typed is in Drafts. False while another save or
    /// a send is still running, or when saving failed (the reason is showing).
    /// </summary>
    internal async Task<bool> KeepAsync()
    {
        // Words typed while it was saving are saved in their turn.
        for (var turn = 0; turn < 3 && HasChanges && !IsWorking; turn++)
        {
            await SaveDraft();
            if (MessageIsProblem)
                break;
        }
        return !HasChanges;
    }

    /// <summary>A problem to show in the bar, from the screen (a file that isn't a picture).</summary>
    public void Tell(string problem) => Say(problem, true);

    private void Say(string message, bool problem)
    {
        Message = message;
        MessageIsProblem = problem;
    }
}

public partial class ComposeAttachmentViewModel(OutgoingAttachment attachment, ComposeViewModel owner) : ViewModelBase
{
    public OutgoingAttachment Attachment => attachment;
    public string Name => attachment.FileName;
    public string Size => AttachmentViewModel.FormatSize(attachment.Size);

    [RelayCommand]
    private void Remove() => owner.Remove(this);
}
