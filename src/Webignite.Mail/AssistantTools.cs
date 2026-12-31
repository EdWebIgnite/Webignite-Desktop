using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Mail;

/// <summary>
/// What Claude and ChatGPT can do with mail, through the connector: list mailboxes, search, read, save drafts,
/// make, rename and remove (empty) folders and file mail into them (AssistantTools.Folders.cs, every move logged with
/// Put back), and make rules for new mail (AssistantTools.Rules.cs). There is deliberately no way to send or delete
/// mail here.
/// </summary>
public sealed partial class AssistantTools(LocalStore store, MailService mail, TimeProvider? clock = null, IAssistantFileHelp? files = null)
{
    private readonly TimeProvider clock = clock ?? TimeProvider.System;

    /// <summary>Folders checked against the server if the copy here is older than this.</summary>
    public static readonly TimeSpan FreshEnough = TimeSpan.FromMinutes(3);

    public sealed record MailboxInfo(string Address, string Name, bool SendsInvoices, IReadOnlyList<FolderInfo> Folders);
    public sealed record FolderInfo(string Name, string Path, string Role, int Unread, int Total);
    public sealed record MailListItem(string Id, string Mailbox, string Folder, DateTimeOffset Date, string? From, string To, string Subject,
        string Preview, bool Unread, bool Flagged, bool Answered, bool HasAttachments);
    public sealed record SearchResult(IReadOnlyList<MailListItem> Mail, string? Note, int? NextOffset = null);
    public sealed record AttachmentInfo(string FileName, string ContentType, long Size);
    /// <remarks><paramref name="RepliesGoTo"/> is set when replies would go to another domain than the sender's: be wary.</remarks>
    public sealed record MailContent(string Warning, string Id, string Mailbox, string Folder, DateTimeOffset Date, string? From,
        string To, string Cc, string Subject, string? InReplyTo, string Text, IReadOnlyList<AttachmentInfo> Attachments, string? RepliesGoTo = null);
    public sealed record DraftSaved(string Mailbox, string Subject, string To, string Message);

    private IReadOnlyList<MailAccount> Visible() => AssistantMail.Visible(store.ListMailAccounts());

    public IReadOnlyList<MailboxInfo> ListMailboxes() =>
        Visible().Select(a => new MailboxInfo(a.Address, a.DisplayName, a.SendsInvoices,
            store.ListMailFolders(a.Id).Select(f => new FolderInfo(f.Name, f.Path, f.Role.ToString().ToLowerInvariant(), f.Unread, f.Total)).ToList()))
        .ToList();

    /// <summary>
    /// Searches mail. With no words it lists the newest mail in a folder (the inbox unless another is named).
    /// Folders are brought up to date from the server first when the copy on this PC is a few minutes old. Days can
    /// be asked for (<paramref name="fromDate"/>, <paramref name="toDate"/>); when they reach back past the mail
    /// kept on this PC, older mail is fetched from the server first, a few hundred at a time, as Load older does.
    /// Results come a page at a time: <see cref="SearchResult.NextOffset"/> says where the next page starts.
    /// </summary>
    public async Task<SearchResult> SearchAsync(string? query, string? mailbox, string? folder, bool unreadOnly, int limit,
        string? client = null, string? fromDate = null, string? toDate = null, int offset = 0, CancellationToken cancel = default)
    {
        if (AssistantMail.Days(fromDate, toDate, clock.LocalTimeZone, out var problem) is not { } days)
            return new SearchResult([], problem);
        ClientMail? withClient = null;
        if (!string.IsNullOrWhiteSpace(client))
        {
            var clients = store.ListClients();
            // By their name or the one they trade under, whole first.
            var match = clients.FirstOrDefault(c => c.Name.Equals(client.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? clients.FirstOrDefault(c => c.Called.Equals(client.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? clients.FirstOrDefault(c => c.Name.Contains(client.Trim(), StringComparison.OrdinalIgnoreCase) || c.Called.Contains(client.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is null)
                return new SearchResult([], $"No client called {client} in Ignis.");
            withClient = new ClientMail(match);
            if (withClient.IsEmpty)
                return new SearchResult([], $"{match.Name} has no email address or website in Ignis, so their mail can't be found by client. Search by name instead.");
        }
        var visible = Visible();
        if (visible.Count == 0)
            return new SearchResult([], "No mailboxes are shared with assistants. The user can allow it per mailbox in Ignis, under Mail, Manage mailboxes.");
        var accounts = visible;
        if (!string.IsNullOrWhiteSpace(mailbox))
        {
            if (AssistantMail.FindMailbox(visible, mailbox) is not { } one)
                return new SearchResult([], $"No shared mailbox called {mailbox}. Shared: {string.Join(", ", visible.Select(a => a.Address))}.");
            accounts = [one];
        }
        limit = Math.Clamp(limit <= 0 ? 20 : limit, 1, AssistantMail.MaxResults);
        offset = Math.Clamp(offset, 0, AssistantMail.MaxOffset);
        var wanted = offset + limit + 1;

        var notes = new List<string>();
        var folders = accounts.SelectMany(a => PickFolders(a, folder)).ToList();
        if (folders.Count == 0)
            return new SearchResult([], $"No folder called {folder}. Use list_mailboxes to see the folders.");
        foreach (var (account, path) in folders)
            await Refresh(account, path, notes, cancel);
        if (days.IsAny)
            await FetchOlderAsync(OlderFolders(accounts, folder, folders, withClient is not null || !string.IsNullOrWhiteSpace(query)), days, notes, cancel);

        bool InFolders(MailSummary s) => string.IsNullOrWhiteSpace(folder) || folders.Any(f => f.Account.Id == s.AccountId && f.Path == s.Folder);
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<MailSummary> found = withClient is not null || words.Length > 0
            ? store.FindMail(accounts.Select(a => a.Id), s => InFolders(s) && (!unreadOnly || !s.Seen)
                && (withClient is null || withClient.Matches(s)) && words.All(w => MailSearch.Matches(s, w)), Math.Max(wanted, 500), days, cancel)
            : folders.SelectMany(f => store.ListMailSummaries(f.Account.Id, f.Path, unreadOnly ? 5000 : wanted, days)).Where(s => !unreadOnly || !s.Seen);
        var page = found.OrderByDescending(s => s.Date).Skip(offset).Take(limit + 1).ToList();
        var list = page.Take(limit).Select(s => Item(s, accounts.First(a => a.Id == s.AccountId))).ToList();
        int? next = page.Count > limit && offset + limit < AssistantMail.MaxOffset ? offset + limit : null;
        if (next is { } more)
            notes.Add($"There is more: search again the same way with offset {more} for the next {limit}.");
        return new SearchResult(list, notes.Count == 0 ? null : string.Join(" ", notes.Distinct()), next);
    }

    /// <summary>
    /// Folders whose older mail is fetched for a search over days: the folder asked for, or, when a search runs over
    /// every folder, each mailbox's inbox and sent mail (other folders are searched as far back as this PC has them).
    /// </summary>
    private List<(MailAccount Account, string Path)> OlderFolders(IReadOnlyList<MailAccount> accounts, string? folder,
        List<(MailAccount Account, string Path)> asked, bool everyFolder)
    {
        if (!string.IsNullOrWhiteSpace(folder) || !everyFolder)
            return asked;
        return [.. accounts.SelectMany(a => store.ListMailFolders(a.Id).Where(f => f.Role is FolderRole.Inbox or FolderRole.Sent).Select(f => (a, f.Path)))];
    }

    /// <summary>Rounds of Load older one search may do (a few hundred mails each), so a search answers in good time.</summary>
    public const int OlderRounds = 6;

    private async Task FetchOlderAsync(List<(MailAccount Account, string Path)> folders, MailDays days, List<string> notes, CancellationToken cancel)
    {
        var rounds = 0;
        foreach (var (account, path) in folders)
        {
            while (Short(account, path) && rounds < OlderRounds)
            {
                rounds++;
                var before = store.MailKept(account.Id, path).Kept;
                try
                {
                    await mail.SyncFolderAsync(account, path, older: true, cancel: cancel);
                }
                catch (MailException e)
                {
                    notes.Add($"Couldn't fetch older mail from {account.Address} ({e.Message}).");
                    break;
                }
                if (store.MailKept(account.Id, path).Kept <= before)
                    break;
            }
            if (Short(account, path) && store.MailKept(account.Id, path).Oldest is { } oldest)
                notes.Add($"{FolderName(account, path)} of {account.Address} only goes back to "
                    + $"{oldest.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)} on the user's PC so far: "
                    + "search again the same way to fetch older mail.");
        }

        bool Short(MailAccount account, string path)
        {
            var kept = store.MailKept(account.Id, path);
            var onServer = store.ListMailFolders(account.Id).FirstOrDefault(f => f.Path == path)?.Total ?? 0;
            return AssistantMail.NeedsOlder(days, kept.Kept, onServer, kept.Oldest);
        }
    }

    public sealed record ThreadMailText(string Id, DateTimeOffset Date, string? From, string Text);
    public sealed record ThreadSummaryRequest(string Warning, string Instructions, string Subject, int Mails, string SummaryFromThePc, IReadOnlyList<ThreadMailText> Mail);

    /// <summary>What the assistant is asked to write from a conversation: a summary only.</summary>
    public const string SummaryInstructions =
        "Write a short summary of this conversation for the user: who is in it, who wants what, what was agreed, what is still open, and any dates. "
        + "A summary only: don't reply, draft or send anything unless the user asks. SummaryFromThePc is what Ignis worked out by itself; write a better one.";

    /// <summary>
    /// The whole conversation a mail is in (in every folder of its mailbox, oldest first), each mail's newest words,
    /// with Webignite's own summary and the instruction to write a summary only. Reads; changes nothing.
    /// </summary>
    public async Task<ThreadSummaryRequest> ThreadSummaryAsync(string id, CancellationToken cancel = default)
    {
        var (account, summary) = Find(id);
        var all = store.ListMailFolders(account.Id).SelectMany(f => store.ListMailSummaries(account.Id, f.Path, 1000));
        var thread = MailThreads.Group(all, own: [account.Address]).FirstOrDefault(t => t.Messages.Any(m => m.Folder == summary.Folder && m.Uid == summary.Uid))?.Messages ?? [summary];
        var texts = new List<ThreadMailText>();
        var messages = new List<ThreadMessage>();
        foreach (var m in thread.TakeLast(30))
        {
            string text;
            try
            {
                text = MailReader.Read(await mail.GetMessageAsync(account, m.Folder, m.Uid, cancel), allowRemoteImages: false).Text;
            }
            catch (MailException)
            {
                text = m.Preview;
            }
            var fresh = ThreadSummaries.Fresh(text);
            texts.Add(new ThreadMailText(AssistantMail.Id(m), m.Date, m.From?.ToString(), AssistantMail.Trim(fresh)));
            messages.Add(new ThreadMessage(m.From?.Name, m.From?.Address ?? "", m.Date, text));
        }
        var own = store.ListMailAccounts().Select(a => a.Address);
        return new ThreadSummaryRequest(AssistantMail.Warning, SummaryInstructions, summary.Subject, texts.Count,
            ThreadSummaries.Text(ThreadSummaries.Summarise(messages, own, dayFirst: null)), texts);
    }

    public async Task<MailContent> ReadAsync(string id, CancellationToken cancel = default)
    {
        var (account, summary) = Find(id);
        var mime = await mail.GetMessageAsync(account, summary.Folder, summary.Uid, cancel);
        var body = MailReader.Read(mime, allowRemoteImages: false);
        return new MailContent(
            AssistantMail.Warning,
            AssistantMail.Id(summary),
            account.Address,
            FolderName(account, summary.Folder),
            summary.Date,
            summary.From?.ToString(),
            Recipients.Format(summary.To),
            Recipients.Format(summary.Cc),
            summary.Subject,
            summary.InReplyTo,
            AssistantMail.Trim(body.Text),
            body.Attachments.Select(a => new AttachmentInfo(a.FileName, a.ContentType, a.Size)).ToList(),
            body.RepliesElsewhere);
    }

    /// <summary>
    /// Saves a draft in a mailbox's Drafts folder. As a reply, it is threaded and addressed like Reply
    /// (or Reply all), quoting the original. The mailbox's signature is added. Nothing is sent.
    /// </summary>
    public async Task<DraftSaved> CreateDraftAsync(string? mailbox, string? replyToId, bool replyAll, IReadOnlyList<string>? to,
        IReadOnlyList<string>? cc, string? subject, string body, string draftedBy, IReadOnlyList<DraftFile>? attachments = null,
        CancellationToken cancel = default)
    {
        var (account, draft) = await BuildDraftAsync(mailbox, replyToId, replyAll, to, cc, subject, body, cancel);
        // Every file is found and checked before anything is saved, so a refused one leaves Drafts as it was.
        var attached = await DraftFilesAsync(attachments, cancel);
        var message = MailComposer.Build(draft, account, files: attached);
        message.Headers.Add(MailComposer.DraftedByHeader, draftedBy);
        // A second go at the same mail replaces the first, so Drafts doesn't fill with copies of one reply.
        var earlier = await EarlierAssistantDraftsAsync(account, draft, cancel);
        await mail.SaveDraftAsync(account, message, earlier.Count > 0 ? earlier[0] : null, cancel);
        foreach (var older in earlier.Skip(1))
        {
            try { await mail.DeleteDraftAsync(account, older, cancel); }
            catch (MailException e) { AppLog.Write("Removing an older assistant draft", e); }
        }
        // Mail open in Ignis shows the new draft, and a mail being written from the earlier one says a newer one came.
        AssistantSignal.Touch(store, "mail", clock);
        return new DraftSaved(account.Address, draft.Subject, Recipients.Format(draft.To),
            $"Saved in the Drafts folder of {account.Address}"
            + (attached.Count > 0 ? $", with {string.Join(", ", attached.Select(f => f.Name))} attached" : "")
            + ". It has not been sent: the user reads it and sends it from Ignis or the phone.");
    }

    /// <summary>
    /// Earlier drafts of the same mail that an assistant saved, newest first: never ones Eddie wrote or changed, and
    /// never one open in Ignis right now, which stay as they are beside the new one.
    /// </summary>
    internal async Task<IReadOnlyList<uint>> EarlierAssistantDraftsAsync(MailAccount account, OutgoingMail draft, CancellationToken cancel)
    {
        if (store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Drafts) is not { } drafts)
            return [];
        await Refresh(account, drafts.Path, [], cancel);
        var found = new List<uint>();
        var open = store.GetSetting<List<DraftOpen>>(DraftsOpen.SettingName) ?? [];
        foreach (var candidate in AssistantMail.SameDraft(store.ListMailSummaries(account.Id, drafts.Path), draft)
                     .Where(d => !DraftsOpen.IsOpen(open, account.Id, d.Uid, clock.GetUtcNow())))
        {
            try
            {
                var bytes = store.GetMailBody(account.Id, drafts.Path, candidate.Uid)
                    ?? await mail.GetMessageAsync(account, drafts.Path, candidate.Uid, cancel);
                var mime = await MimeKit.MimeMessage.LoadAsync(new MemoryStream(bytes), cancel);
                if (mime.Headers.Contains(MailComposer.DraftedByHeader) && !mime.Headers.Contains(MailComposer.EditedHeader))
                    found.Add(candidate.Uid);
            }
            catch (Exception e) when (e is MailException or FormatException or IOException)
            {
                AppLog.Write("Looking at an earlier draft", e);
            }
        }
        return found;
    }

    internal async Task<(MailAccount Account, OutgoingMail Draft)> BuildDraftAsync(string? mailbox, string? replyToId, bool replyAll,
        IReadOnlyList<string>? to, IReadOnlyList<string>? cc, string? subject, string body, CancellationToken cancel = default)
    {
        var visible = Visible();
        MailAccount account;
        OutgoingMail draft;
        if (!string.IsNullOrWhiteSpace(replyToId))
        {
            var (original, summary) = Find(replyToId);
            account = string.IsNullOrWhiteSpace(mailbox) ? original
                : AssistantMail.FindMailbox(visible, mailbox) ?? throw new AssistantException($"No shared mailbox called {mailbox}.");
            var mime = await mail.GetMessageAsync(original, summary.Folder, summary.Uid, cancel);
            draft = MailComposer.Reply(mime, account, store.ListMailAccounts().Select(a => a.Address).ToList(), replyAll) with { AccountId = account.Id };
        }
        else
        {
            account = AssistantMail.FindMailbox(visible, mailbox)
                ?? (visible.Count == 1 && string.IsNullOrWhiteSpace(mailbox) ? visible[0] : throw new AssistantException(
                    visible.Count == 0 ? "No mailboxes are shared with assistants."
                    : $"Say which mailbox to save the draft in: {string.Join(" or ", visible.Select(a => a.Address))}."));
            draft = new OutgoingMail { AccountId = account.Id };
        }

        var parsedTo = Recipients.Parse(string.Join(", ", to ?? []));
        var parsedCc = Recipients.Parse(string.Join(", ", cc ?? []));
        if (AssistantMail.CheckDraft(body, [.. parsedTo.Bad, .. parsedCc.Bad]) is { Count: > 0 } problems)
            throw new AssistantException(string.Join(" ", problems));

        return (account, draft with
        {
            To = to is { Count: > 0 } ? parsedTo.People : draft.To,
            Cc = cc is { Count: > 0 } ? parsedCc.People : draft.Cc,
            Subject = string.IsNullOrWhiteSpace(subject) ? draft.Subject : subject.Trim(),
            Body = body.TrimEnd() + Replies.StartBody(account.Signature),
        });
    }

    private (MailAccount Account, MailSummary Summary) Find(string id)
    {
        if (AssistantMail.ParseId(id) is not { } parsed)
            throw new AssistantException("That isn't a mail id from search_mail.");
        var account = Visible().FirstOrDefault(a => a.Id == parsed.AccountId)
            ?? throw new AssistantException("That mail is in a mailbox that isn't shared with assistants.");
        var summary = store.GetMailSummary(account.Id, parsed.Folder, parsed.Uid)
            ?? throw new AssistantException("That mail is no longer there. Search again.");
        return (account, summary);
    }

    private IEnumerable<(MailAccount Account, string Path)> PickFolders(MailAccount account, string? folder)
    {
        var folders = store.ListMailFolders(account.Id);
        if (string.IsNullOrWhiteSpace(folder))
            return [(account, folders.FirstOrDefault(f => f.Role == FolderRole.Inbox)?.Path ?? "INBOX")];
        var wanted = folder.Trim();
        return folders
            .Where(f => f.Path.Equals(wanted, StringComparison.OrdinalIgnoreCase) || f.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)
                // A role by name (Trash, Sent): not "Other", which is every folder the person made, not one called Other.
                || f.Role != FolderRole.Other && f.Role.ToString().Equals(wanted, StringComparison.OrdinalIgnoreCase))
            .Select(f => (account, f.Path));
    }

    private async Task Refresh(MailAccount account, string path, List<string> notes, CancellationToken cancel)
    {
        var known = store.ListMailFolders(account.Id).FirstOrDefault(f => f.Path == path);
        if (known?.Synced is { } synced && clock.GetUtcNow() - synced < FreshEnough)
            return;
        try
        {
            await mail.SyncFolderAsync(account, path, cancel: cancel);
        }
        catch (MailException e)
        {
            notes.Add($"Couldn't check {account.Address} for new mail ({e.Message}), so this is the copy on the user's PC.");
        }
    }

    private string FolderName(MailAccount account, string path) =>
        store.ListMailFolders(account.Id).FirstOrDefault(f => f.Path == path)?.Name ?? path;

    private MailListItem Item(MailSummary s, MailAccount account) => new(
        AssistantMail.Id(s), account.Address, FolderName(account, s.Folder), s.Date, s.From?.ToString(), Recipients.Format(s.To),
        s.Subject, s.Preview, !s.Seen, s.Flagged, s.Answered, s.HasAttachments);
}

/// <summary>A problem with what an assistant asked for, worded so it can correct itself.</summary>
public sealed class AssistantException(string message) : Exception(message);
