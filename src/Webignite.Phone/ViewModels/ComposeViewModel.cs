using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// Writing a mail: a new one, a reply, a forward, or a draft opened again. Send goes after a few seconds with Undo
/// on the screen; leaving with Back keeps what was typed in Drafts, as Gmail does; Throw away asks first.
/// </summary>
public sealed partial class ComposeViewModel : PhonePage
{
    private readonly OutgoingMail start;
    private readonly byte[]? source;
    private readonly MailSummary? answering;
    private readonly WrittenMail startedAs;
    private IReadOnlyList<Contact>? book;
    private bool handedOver;
    private bool settingBox;

    public ComposeViewModel(PhoneShell shell, MailAccount account, OutgoingMail start, byte[]? source = null, MailSummary? answering = null)
        : base(shell)
    {
        this.start = start;
        this.source = source;
        this.answering = answering;
        Accounts = Services.Store.ListMailAccounts();
        From = Accounts.FirstOrDefault(a => a.Id == account.Id) ?? account;
        DraftUid = start.DraftUid;
        To = Boxed(start.To);
        Cc = Boxed(start.Cc);
        Bcc = Boxed(start.Bcc);
        ShowsCc = Cc.Length > 0 || Bcc.Length > 0;
        Subject = start.Subject;
        Body = start.DraftUid is null && start.Html is null ? start.Body + PhoneWriting.Starting(account.Signature) : start.Body;
        foreach (var attachment in start.Attachments)
            Files.Add(new ComposeFile(attachment.FileName, attachment.Size, attachment.SourceIndex, null));
        startedAs = Written();
    }

    /// <summary>Claude or ChatGPT, when one of them drafted this mail; said above it.</summary>
    public string? DraftedBy => start.DraftedBy;

    public bool HasDraftedBy => DraftedBy is not null;
    public string DraftedByText => $"Drafted by {DraftedBy}. Read it through before you send it.";

    public override string Title => start.DraftUid is not null ? "Draft"
        : start.Quote is { IsForward: true } ? "Forward"
        : start.Quote is not null ? "Reply"
        : "New mail";

    public override string? Subtitle => From.Address;

    public IReadOnlyList<MailAccount> Accounts { get; }

    /// <summary>A new mail can come from any mailbox on the phone; a reply, forward or draft stays with its own.</summary>
    public bool CanPickFrom => Accounts.Count > 1 && start.Quote is null && start.DraftUid is null;

    [ObservableProperty] public partial MailAccount From { get; set; }

    [ObservableProperty] public partial string To { get; set; }
    [ObservableProperty] public partial string Cc { get; set; }
    [ObservableProperty] public partial string Bcc { get; set; }
    [ObservableProperty] public partial bool ShowsCc { get; set; }
    [ObservableProperty] public partial string Subject { get; set; }
    [ObservableProperty] public partial string Body { get; set; }

    /// <summary>The draft on the server this mail replaces, once it has been kept there.</summary>
    public uint? DraftUid { get; private set; }

    public ObservableCollection<ComposeFile> Files { get; } = [];

    /// <summary>The mail being answered or passed on, shown under what's typed and sent with it.</summary>
    public string? Quoted => start.Quote is { } quote ? quote.Header + "\n\n" + quote.Text.Trim() : null;

    public ObservableCollection<Contact> Suggestions { get; } = [];

    [ObservableProperty] public partial bool IsAskingToThrowAway { get; private set; }
    [ObservableProperty] public partial bool IsAskingNoAttachment { get; private set; }

    private string box = "to";

    partial void OnToChanged(string value) => Suggest("to", value);
    partial void OnCcChanged(string value) => Suggest("cc", value);
    partial void OnBccChanged(string value) => Suggest("bcc", value);

    partial void OnFromChanged(MailAccount oldValue, MailAccount newValue)
    {
        // The signature follows the mailbox while nothing has been typed above it.
        if (oldValue is not null && Body.Trim() == PhoneWriting.Starting(oldValue.Signature).Trim())
            Body = PhoneWriting.Starting(newValue.Signature);
        OnPropertyChanged(nameof(Subtitle));
    }

    private void Suggest(string which, string text)
    {
        if (settingBox)
            return;
        box = which;
        Suggestions.Clear();
        if (book is null)
            return;
        foreach (var contact in AddressBook.Match(book, text))
            Suggestions.Add(contact);
    }

    [RelayCommand]
    private void PickSuggestion(Contact contact)
    {
        settingBox = true;
        switch (box)
        {
            case "cc": Cc = AddressBook.Insert(Cc, contact); break;
            case "bcc": Bcc = AddressBook.Insert(Bcc, contact); break;
            default: To = AddressBook.Insert(To, contact); break;
        }
        settingBox = false;
        Suggestions.Clear();
    }

    [RelayCommand]
    private void ShowCopies() => ShowsCc = true;

    public override async Task ShownAsync()
    {
        if (book is not null)
            return;
        var accounts = Accounts;
        var own = accounts.Select(a => a.Address).ToList();
        var now = Services.Now;
        var store = Services.Store;
        // As on the PC: clients and the people in Contacts, when they came over, and whoever is in the newest mail.
        book = await Task.Run(() => AddressBook.Build(store.ListClients(), store.FindMail(accounts.Select(a => a.Id), _ => true, 3000), own, now, store.ListContacts()));
    }

    [RelayCommand]
    private async Task Attach()
    {
        IReadOnlyList<PickedFile> picked;
        try
        {
            picked = await Services.Phone.PickFilesAsync();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            PhoneBackground.Note("Attaching a file", e);
            Say("That file couldn't be read, so nothing was attached. If it's in Drive, check the connection and try again.", problem: true);
            return;
        }
        foreach (var file in picked)
        {
            if (Files.Sum(f => f.Size) + file.Data.Length > OutgoingRules.MaxAttachmentBytes)
            {
                Say($"{file.Name} would make the attachments too big to email together (18 MB at most).", problem: true);
                return;
            }
            Files.Add(new ComposeFile(file.Name, file.Data.Length, null, file.Data));
        }
        if (picked.Count > 0)
            Say("");
    }

    [RelayCommand]
    private void RemoveFile(ComposeFile file) => Files.Remove(file);

    /// <summary>Checks the mail, then hands it to the shell, which sends it after the Undo wait.</summary>
    [RelayCommand]
    private void Send() => TrySend(askAboutAttachment: true);

    [RelayCommand]
    private void SendAnyway() => TrySend(askAboutAttachment: false);

    [RelayCommand]
    private void KeepWriting() => IsAskingNoAttachment = false;

    private void TrySend(bool askAboutAttachment)
    {
        IsAskingNoAttachment = false;
        var to = Recipients.Parse(To);
        var cc = Recipients.Parse(Cc);
        var bcc = Recipients.Parse(Bcc);
        var checking = Outgoing() with
        {
            Attachments = [.. Files.Select(f => new OutgoingAttachment(f.Name, f.Size, SourceIndex: f.SourceIndex))],
        };
        var problems = OutgoingRules.CheckForSending(checking, [.. to.Bad, .. cc.Bad, .. bcc.Bad]);
        if (problems.Count > 0)
        {
            Say(string.Join(" ", problems), problem: true);
            return;
        }
        if (askAboutAttachment && OutgoingRules.MentionsMissingAttachment(checking))
        {
            IsAskingNoAttachment = true;
            return;
        }
        Say("");
        handedOver = true;
        Shell.Back();
        Shell.SendAfterUndo(this).Forget("Sending a mail");
    }

    /// <summary>Undo was tapped before the mail went: it's open again, as it was.</summary>
    internal void Undone() => handedOver = false;

    // Going to Drafts while the Undo wait runs; anything else that touches the draft waits for it.
    private Task keeping = Task.CompletedTask;

    /// <summary>
    /// Keeps the mail in Drafts while Undo is offered and it goes, as Android may close Ignis at any moment behind
    /// another app: then it is still in Drafts. The draft is taken away once the mail has gone.
    /// </summary>
    internal void KeepWhileGoing() => keeping = KeepNow();

    private async Task KeepNow()
    {
        try
        {
            DraftUid = await SaveDraft();
        }
        catch (MailException)
        {
            // Sending is tried all the same, and says what is wrong if that fails too.
        }
    }

    /// <summary>Sends the mail now. A mail that didn't go is kept in Drafts, unless it may have gone after all.</summary>
    internal async Task<(bool Sent, string Said)> SendNowAsync()
    {
        await keeping;
        try
        {
            var (from, uid, build) = (From, DraftUid, Built());
            var note = await Services.MailAsync(mail => mail.SendAsync(from, build(), answering, uid));
            return (true, note ?? "Sent.");
        }
        catch (MailMayHaveGoneException e)
        {
            return (false, e.Message);
        }
        catch (MailException e)
        {
            try
            {
                DraftUid = await SaveDraft();
                return (false, e.Message + " It's kept in Drafts.");
            }
            catch (MailException)
            {
                return (false, e.Message + " It couldn't be kept in Drafts either.");
            }
        }
    }

    [RelayCommand]
    private async Task KeepDraft()
    {
        // Back pressed while this goes doesn't keep it a second time.
        handedOver = true;
        await keeping;
        if (await Busy(async () => DraftUid = await SaveDraft()))
        {
            Shell.Done(this);
            Shell.Tell("Kept in Drafts.");
        }
        else
            StillHere();
    }

    [RelayCommand]
    private void ThrowAway() => IsAskingToThrowAway = true;

    [RelayCommand]
    private void DontThrowAway() => IsAskingToThrowAway = false;

    [RelayCommand]
    private async Task ConfirmThrowAway()
    {
        IsAskingToThrowAway = false;
        // Back pressed while this goes doesn't keep it in Drafts again.
        handedOver = true;
        await keeping;
        if (DraftUid is { } uid && !await Busy(() => Services.MailAsync(mail => mail.DeleteDraftAsync(From, uid))))
        {
            StillHere();
            return;
        }
        Shell.Done(this);
        Shell.Tell(DraftUid is null ? "Thrown away." : "Draft thrown away.");
    }

    // It didn't work: the mail is open as it was, and opened again when it was left meanwhile.
    private void StillHere()
    {
        handedOver = false;
        if (!Shell.Has(this))
            Shell.Go(this);
    }

    /// <summary>
    /// Leaving with Back keeps anything typed in Drafts, so nothing is lost by a slip of the thumb. If it can't be kept
    /// there (no signal), the mail opens again with the reason, rather than what was typed being lost.
    /// </summary>
    public override void Closed()
    {
        if (handedOver || !PhoneWriting.Changed(startedAs, Written()))
            return;
        handedOver = true;
        Shell.Tell("Kept in Drafts.");
        KeepAfterLeaving().Forget("Keeping a mail in Drafts");
    }

    private async Task KeepAfterLeaving()
    {
        // Never put the mail back up inside the step that took it off: the shell is still busy with its screens then.
        await Task.Yield();
        await keeping;
        try
        {
            DraftUid = await SaveDraft();
        }
        catch (MailException e)
        {
            handedOver = false;
            Shell.Go(this);
            Say(e.Message + " The mail couldn't be kept in Drafts, so it's open again.", problem: true);
            Shell.CloseNoteCommand.Execute(null);
        }
    }

    private WrittenMail Written() => new(To, Cc, Bcc, Subject, Body, Files.Count);

    /// <summary>The mail as typed. A draft written on the PC keeps its formatting until its words are changed here.</summary>
    private OutgoingMail Outgoing()
    {
        var keepsHtml = start.Html is not null && Body.Replace("\r", "", StringComparison.Ordinal).Trim() == start.Body.Replace("\r", "", StringComparison.Ordinal).Trim();
        return start with
        {
            AccountId = From.Id,
            To = Recipients.Parse(To).People,
            Cc = Recipients.Parse(Cc).People,
            Bcc = Recipients.Parse(Bcc).People,
            Subject = Subject,
            Body = Body,
            Html = keepsHtml ? start.Html : null,
            Images = keepsHtml ? start.Images : [],
            Attachments = [.. Files.Where(f => f.SourceIndex is not null).Select(f => new OutgoingAttachment(f.Name, f.Size, SourceIndex: f.SourceIndex))],
            DraftUid = DraftUid,
        };
    }

    // What's typed is taken down here and now; the mail is put together from it later, away from the screen, as big
    // attachments take a while.
    private Func<MimeKit.MimeMessage> Built()
    {
        var (mail, from) = (Outgoing(), From);
        List<(string Name, byte[] Data)> files = [.. Files.Where(f => f.Data is not null).Select(f => (f.Name, f.Data!))];
        return () => MailComposer.Build(mail, from, source, files);
    }

    private Task<uint?> SaveDraft()
    {
        var (from, uid, draft) = (From, DraftUid, Draft());
        return Services.MailAsync(mail => mail.SaveDraftAsync(from, draft(), uid));
    }

    /// <summary>
    /// The mail as kept in Drafts: an assistant's draft still says who drafted it, and that it was changed since, so
    /// Claude or ChatGPT saving the same mail again doesn't replace it. The mail that goes carries neither.
    /// </summary>
    private Func<MimeKit.MimeMessage> Draft()
    {
        var build = Built();
        return () =>
        {
            var message = build();
            if (DraftedBy is { } who)
            {
                message.Headers.Add(MailComposer.DraftedByHeader, who);
                message.Headers.Add(MailComposer.EditedHeader, "yes");
            }
            return message;
        };
    }

    private static string Boxed(IReadOnlyList<MailPerson> people) => people.Count == 0 ? "" : Recipients.Format(people) + ", ";
}

/// <summary>A file going with the mail: one of the original mail's (by its place in it) or one picked on the phone.</summary>
public sealed record ComposeFile(string Name, long Size, int? SourceIndex, byte[]? Data)
{
    public string SizeText => ReaderConverters.Show(Size);
}
