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

    private readonly Action<IReadOnlyList<MailPerson>>? sent;

    /// <summary>The quote or invoice this mail takes to the client, by id; null for any other mail.</summary>
    internal string? Document { get; }

    /// <summary>
    /// A quote's or invoice's mail: it is marked emailed once this has gone. Kept in Drafts meanwhile, the draft says
    /// which it is for, so it is marked all the same when the mail is opened and sent from there later.
    /// </summary>
    internal static ComposeViewModel For(PhoneShell shell, MailAccount account, OutgoingMail start, string documentId, byte[]? source = null,
        IReadOnlyList<PickedFile>? files = null) =>
        new(shell, account, start, source, files: files, sent: to => shell.Services.Billing.Emailed(documentId, to), document: documentId);

    /// <summary>A draft opened again: a quote's or invoice's mail that didn't go the first time still marks it emailed.</summary>
    internal static ComposeViewModel FromDrafts(PhoneShell shell, MailAccount account, OutgoingMail draft, byte[] source) =>
        shell.Services.Billing.MailedBy(source) is { } documentId ? For(shell, account, draft, documentId, source) : new(shell, account, draft, source: source);

    /// <param name="files">Files made on the phone that go with it, such as an invoice's PDF.</param>
    /// <param name="sent">What follows once it has gone, with who it went to.</param>
    /// <param name="document">The quote or invoice it is for (<see cref="Document"/>).</param>
    public ComposeViewModel(PhoneShell shell, MailAccount account, OutgoingMail start, byte[]? source = null, MailSummary? answering = null,
        IReadOnlyList<PickedFile>? files = null, Action<IReadOnlyList<MailPerson>>? sent = null, string? document = null)
        : base(shell)
    {
        this.sent = sent;
        Document = document;
        this.start = start;
        this.source = source;
        this.answering = answering;
        Accounts = Services.Store.ListMailAccounts();
        From = Accounts.FirstOrDefault(a => a.Id == account.Id) ?? account;
        DraftUid = start.DraftUid;
        draftIn = DraftUid is null ? null : From;
        To = Boxed(start.To);
        Cc = Boxed(start.Cc);
        Bcc = Boxed(start.Bcc);
        ShowsCc = Cc.Length > 0 || Bcc.Length > 0;
        Subject = start.Subject;
        Body = start.DraftUid is null && start.Html is null ? start.Body + PhoneWriting.Starting(account.Signature) : start.Body;
        foreach (var attachment in start.Attachments)
            Files.Add(new ComposeFile(attachment.FileName, attachment.Size, attachment.SourceIndex, null));
        foreach (var file in files ?? [])
            Files.Add(new ComposeFile(file.Name, file.Data.Length, null, file.Data));
        startedAs = Written();
    }

    /// <summary>A quote or invoice goes now, as it is marked emailed the moment it has.</summary>
    public bool CanSendLater => sent is null;

    /// <summary>
    /// A quote's or invoice's own mail has its PDF on it and its amount in the words, so it waits for the fingerprint
    /// like the quote or invoice it came from, and stays out of the recent apps picture.
    /// </summary>
    public override bool IsMoney => sent is not null;

    /// <summary>A quote or invoice mail goes out in the layout set up on the PC, around the words.</summary>
    public bool HasLayout => start.Layout is not null;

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

    // The mailbox that draft is in. A new mail can be moved to another mailbox after it was kept (Send, Undo, From), and
    // there the number means nothing: it may be the number of another draft altogether.
    private MailAccount? draftIn;

    // The draft this mail replaces in a mailbox's Drafts: none when it was kept in another mailbox.
    private uint? DraftIn(MailAccount mailbox) => draftIn?.Id == mailbox.Id ? DraftUid : null;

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
        Add(picked);
    }

    private void Add(IReadOnlyList<PickedFile> picked)
    {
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

    /// <summary>Sends it at a time picked now: it waits in Drafts and the phone sends it, open or not.</summary>
    [RelayCommand]
    private void SendLater()
    {
        if (Ready(askAboutAttachment: false) is null)
            return;
        Shell.Go(new PickTimeViewModel(Shell, "Send later", "Send it then", when => SendAt(when).Forget("Setting a mail to go later")));
    }

    internal async Task SendAt(DateTimeOffset when)
    {
        // Back pressed while this goes doesn't keep it a second time, nor does it take another screen off after.
        handedOver = true;
        await keeping;
        string messageId = "";
        if (!await Busy(async () =>
        {
            messageId = await KeepInDrafts();
        }))
        {
            StillHere();
            return;
        }

        if (DraftUid is not { } kept)
        {
            StillHere();
            Say("The mail server didn't say where it kept the draft, so it can't go by itself. Send it now, or find it in Drafts later.", problem: true);
            return;
        }
        var people = Recipients.Parse(To).People.Concat(Recipients.Parse(Cc).People).Concat(Recipients.Parse(Bcc).People).ToList();
        PhoneLater.SendAt(Services, new ScheduledSend
        {
            Id = ScheduledSend.NewId(), AccountId = From.Id, DraftUid = kept, MessageId = messageId, SendAt = when, To = Recipients.Short(people), Subject = Subject,
        });
        Shell.Done(this);
        Shell.Tell("It goes " + Core.Mail.SendLater.When(when, Services.Now) + " and waits in Drafts until then.");
    }

    /// <summary>Where the cursor is in the words, so a saved reply goes in there.</summary>
    [ObservableProperty] public partial int Caret { get; set; }

    [RelayCommand]
    private void PickSavedReply()
    {
        // What was typed above the signature, to keep as a reply of its own.
        var signature = PhoneWriting.Starting(From.Signature);
        var typed = signature.Length > 0 && Body.EndsWith(signature, StringComparison.Ordinal) ? Body[..^signature.Length] : Body;
        Shell.Go(new SavedRepliesViewModel(Shell, typed, text =>
        {
            var to = Recipients.Parse(To).People.FirstOrDefault();
            var client = SavedReplies.ClientFor(Services.Store.ListClients(), to?.Address);
            (Body, Caret) = SavedReplies.Insert(Body, Caret, SavedReplies.Fill(text, SavedReplies.FirstName(to, client, Services.Store.ListContacts()), client?.Called));
        }));
    }

    [RelayCommand]
    private async Task TakePhoto()
    {
        if (await Services.Phone.TakePhotoAsync() is { } photo)
            Add([photo]);
    }

    private void TrySend(bool askAboutAttachment)
    {
        if (Ready(askAboutAttachment) is null)
            return;
        handedOver = true;
        Shell.Back();
        Shell.SendAfterUndo(this).Forget("Sending a mail");
    }

    // The mail checked for sending; null, with what's wrong said, when it can't go yet.
    private OutgoingMail? Ready(bool askAboutAttachment)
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
            return null;
        }
        if (askAboutAttachment && OutgoingRules.MentionsMissingAttachment(checking))
        {
            IsAskingNoAttachment = true;
            return null;
        }
        Say("");
        return checking;
    }

    /// <summary>Undo was tapped before the mail went: it's open again, as it was.</summary>
    internal void Undone() => handedOver = false;

    /// <summary>It neither went nor could be kept: back up as it was typed, saying why.</summary>
    internal void CameBack(string why)
    {
        handedOver = false;
        Say(why, problem: true);
    }

    // Going to Drafts while the Undo wait runs; anything else that touches the draft waits for it.
    private Task keeping = Task.CompletedTask;

    /// <summary>
    /// Keeps the mail in Drafts while Undo is offered and it goes, as Android may close Ignis at any moment behind
    /// another app: then it is still in Drafts. The draft is taken away once the mail has gone.
    /// </summary>
    internal void KeepWhileGoing() => keeping = KeepNow(keeping);

    // After whatever is going to Drafts already (kept as Ignis went out of sight, a moment before Send): started beside
    // it, each would add a draft of its own, and only the last would be taken away once the mail has gone.
    private async Task KeepNow(Task before)
    {
        await before;
        try
        {
            await KeepInDrafts();
        }
        catch (MailException)
        {
            // Sending is tried all the same, and says what is wrong if that fails too.
        }
    }

    /// <summary>Sends the mail now. A mail that didn't go is kept in Drafts, unless it may have gone after all.</summary>
    /// <summary>Sends it. When it neither went nor could be kept in Drafts, <c>Kept</c> is false and the mail must come back up.</summary>
    internal async Task<(bool Sent, bool Kept, string Said)> SendNowAsync()
    {
        await keeping;
        try
        {
            var (from, build) = (From, Built());
            var uid = DraftIn(from);
            var note = await Services.MailAsync(mail => mail.SendAsync(from, build(), answering, uid));
            // Kept in one mailbox and sent from another: the draft left there goes too, or it could be sent again later.
            if (draftIn is { } was && was.Id != from.Id && DraftUid is { } left)
            {
                (DraftUid, draftIn) = (null, null);
                await DropDraft(was, left);
            }
            if (sent is not null)
            {
                sent([.. Recipients.Parse(To).People]);
                Shell.DocumentsChanged();
            }
            return (true, true, note ?? "Sent.");
        }
        catch (MailMayHaveGoneException e)
        {
            // Never offered again by itself, or it could go twice.
            return (false, true, e.Message);
        }
        catch (MailException e)
        {
            try
            {
                await KeepInDrafts();
                return (false, true, e.Message + " It's kept in Drafts.");
            }
            catch (MailException)
            {
                return (false, false, e.Message + " The mail couldn't be kept in Drafts, so it's open again.");
            }
        }
    }

    [RelayCommand]
    private async Task KeepDraft()
    {
        // Back pressed while this goes doesn't keep it a second time.
        handedOver = true;
        await keeping;
        if (await Busy(KeepInDrafts))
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
        if (DraftUid is { } uid && draftIn is { } mailbox && !await Busy(() => Services.MailAsync(mail => mail.DeleteDraftAsync(mailbox, uid))))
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
    private WrittenMail? keptAs;

    /// <summary>
    /// Out of sight with a mail half written: Android may close Ignis behind the other app, so what is typed goes to
    /// Drafts now, without a word. It stays the same draft as writing goes on, and goes when the mail is sent or thrown away.
    /// </summary>
    public override void GoingAway()
    {
        var written = Written();
        if (handedOver || !PhoneWriting.Changed(keptAs ?? startedAs, written))
            return;
        keptAs = written;
        keeping = KeepQuietly(keeping);
        keeping.Forget("Keeping a mail in Drafts");
    }

    private async Task KeepQuietly(Task before)
    {
        await before;
        try
        {
            await KeepInDrafts();
        }
        catch (MailException)
        {
            // No signal: it is still on the screen, and kept the next time.
            keptAs = null;
        }
    }

    public override void Closed()
    {
        if (handedOver || !PhoneWriting.Changed(startedAs, Written()))
            return;
        handedOver = true;
        KeepAfterLeaving(Shell.Tell("Kept in Drafts.")).Forget("Keeping a mail in Drafts");
    }

    private async Task KeepAfterLeaving(ShellNote said)
    {
        // Never put the mail back up inside the step that took it off: the shell is still busy with its screens then.
        await Task.Yield();
        await keeping;
        try
        {
            await KeepInDrafts();
        }
        catch (MailException e)
        {
            handedOver = false;
            Shell.Go(this);
            Say(e.Message + " The mail couldn't be kept in Drafts, so it's open again.", problem: true);
            Shell.Unsay(said);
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
            DraftUid = DraftIn(From),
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

    /// <summary>
    /// Keeps the mail in the Drafts of the mailbox it goes from, in place of the copy kept there before, and gives the
    /// Message-ID it was kept with. A copy kept in another mailbox, before From was changed, is taken out of that one
    /// once the new copy is safe: its number is never used in this mailbox, where it would be another draft's.
    /// </summary>
    private async Task<string> KeepInDrafts()
    {
        var (from, draft) = (From, Draft());
        var (was, old) = (draftIn, DraftUid);
        var same = was?.Id == from.Id;
        var messageId = "";
        var kept = await Services.MailAsync(mail =>
        {
            var message = draft();
            messageId = message.MessageId ?? "";
            return mail.SaveDraftAsync(from, message, same ? old : null);
        });
        (DraftUid, draftIn) = (kept, kept is null ? null : from);
        if (!same && was is not null && old is { } left)
            await DropDraft(was, left);
        // The Drafts list, when it is open, shows the copy kept now rather than the one it took the place of.
        Shell.MailChangedElsewhere();
        return messageId;
    }

    // Left behind it is only a spare copy, so a mail server that can't be reached now is no reason to stop.
    private async Task DropDraft(MailAccount mailbox, uint uid)
    {
        try
        {
            await Services.MailAsync(mail => mail.DeleteDraftAsync(mailbox, uid));
        }
        catch (MailException e)
        {
            PhoneBackground.Note("Taking the earlier draft out of " + mailbox.Address, e);
        }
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
            if (Document is { } about)
                message.Headers.Add(MailComposer.DocumentHeader, about);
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
