using System.Collections.Concurrent;
using Webignite.Core.Assistants;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Desktop;

/// <summary>
/// The drafts Claude and ChatGPT saved, found in each mailbox's Drafts folder by the header they carry
/// (<see cref="MailComposer.DraftedByHeader"/>). Only the copy kept on this PC is read, and only its headers; the
/// connector keeps a copy of every draft it saves, so theirs are always there. What a draft says is remembered by its
/// Message-ID, so a list read again doesn't open every draft again.
/// </summary>
public sealed class AssistantDrafts(AppServices services)
{
    private readonly ConcurrentDictionary<(string Account, string Folder, uint Uid, string? MessageId), string> seen = new();

    public IReadOnlyList<AssistantDraft> Find()
    {
        var found = new List<AssistantDraft>();
        foreach (var account in services.Store.ListMailAccounts())
        {
            if (services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Drafts) is not { } drafts)
                continue;
            foreach (var mail in services.Store.ListMailSummaries(account.Id, drafts.Path, 500))
            {
                var key = (account.Id, drafts.Path, mail.Uid, mail.MessageId);
                if (!seen.TryGetValue(key, out var who))
                {
                    who = services.Store.GetMailBody(account.Id, drafts.Path, mail.Uid) is { } bytes ? MailComposer.DraftedByOf(bytes) ?? "" : "";
                    seen[key] = who;
                }
                if (who.Length > 0)
                    found.Add(new AssistantDraft(mail, who));
            }
        }
        return found;
    }
}
