using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Assistants;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Mail's From Claude and ChatGPT, shown in the list's place while it is open: the mail they prepared that waits to be
/// confirmed (the same ones as Overview's Waiting for you to confirm) and the drafts they saved, newest first. One
/// click opens one in the editor; Decline lets a prepared mail go and Delete draft puts a draft in Trash, both with Undo.
/// Nothing here sends.
/// </summary>
public sealed partial class MailAssistantsPart(AppServices services, MailViewModel owner) : ObservableObject
{
    public ObservableCollection<AssistantMailRow> Items { get; } = [];

    public bool IsEmpty => Items.Count == 0;

    public const string EmptyText = "Nothing from Claude or ChatGPT waits here. Mail they prepare, and drafts they save, show here until you send or let them go.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage), nameof(WritingElsewhere))]
    public partial string Message { get; private set; } = "";

    public bool HasMessage => Message.Length > 0;

    /// <summary>One couldn't open because another mail is being written: Show that mail goes to it.</summary>
    public bool WritingElsewhere => Message == MailDrafts.AnotherOpen;

    /// <summary>How many wait, for the count beside the folder row.</summary>
    public int Count() => AssistantMailbox.Count(services.Proposals.Waiting, services.AssistantDrafts.Find());

    /// <summary>Reads the list again, newest first.</summary>
    public void Load()
    {
        var mailboxes = services.Store.ListMailAccounts().ToDictionary(a => a.Id, a => a.Address);
        Items.Clear();
        foreach (var entry in AssistantMailbox.Entries(services.Proposals.Waiting, services.AssistantDrafts.Find()))
            Items.Add(new AssistantMailRow(entry, entry.Draft is { } d ? mailboxes.GetValueOrDefault(d.Mail.AccountId) : null, this));
        OnPropertyChanged(nameof(IsEmpty));
    }

    internal async Task Open(AssistantMailEntry entry)
    {
        Message = "";
        if (entry.Proposal is { } proposal)
        {
            // Confirm opens it in Mail and takes it off here and Overview; sending it is still the person's.
            Message = await services.Proposals.ConfirmAsync(proposal) ?? "";
            return;
        }
        if (entry.Draft is not { } draft || services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == draft.Mail.AccountId) is not { } account)
            return;
        if (owner.Composer?.Edits(account.Id, draft.Mail.Uid) == true)
        {
            owner.ShowWriting();
            return;
        }
        byte[] mime;
        try
        {
            mime = await services.Mail.GetMessageAsync(account, draft.Mail.Folder, draft.Mail.Uid);
        }
        catch (MailException e)
        {
            Message = e.Message;
            return;
        }
        if (owner.Compose(MailComposer.FromDraft(mime, account, draft.Mail.Uid), source: mime))
            owner.SendingPart.EditorOpened(account.Id, draft.Mail.Uid);
        else
            Message = MailDrafts.AnotherOpen;
    }

    internal async Task Dismiss(AssistantMailEntry entry)
    {
        Message = "";
        if (entry.Proposal is { } proposal)
        {
            services.Proposals.Decline(proposal);
            return;
        }
        if (entry.Draft is { } draft)
        {
            await owner.DeleteMail([draft.Mail]);
            owner.Reload();
        }
    }

    [RelayCommand]
    private void ShowWriting()
    {
        Message = "";
        owner.ShowWriting();
    }
}

/// <summary>One row: what it is, who prepared it and when, with Open and Decline or Delete draft.</summary>
public sealed partial class AssistantMailRow(AssistantMailEntry entry, string? mailbox, MailAssistantsPart owner)
{
    public AssistantMailEntry Entry => entry;
    public string Title => entry.Title;
    public string Detail => entry.What(mailbox) + "  ·  " + MailRowViewModel.ShowWhen(entry.When);

    /// <summary>The first words of the mail.</summary>
    public string Preview => entry.Proposal?.Body is { } body
        ? string.Join(' ', body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim() is var text && text.Length > 140 ? text[..140] + "…" : text
        : entry.Draft?.Mail.Preview ?? "";

    public bool HasPreview => Preview.Length > 0;
    public string DismissText => entry.IsDraft ? "Delete draft" : "Decline";

    public string DismissTip => entry.IsDraft ? "Puts the draft in Trash, with Undo" : "Lets it go, with Undo. It goes from Overview too.";

    [RelayCommand]
    private Task Open() => owner.Open(entry);

    [RelayCommand]
    private Task Dismiss() => owner.Dismiss(entry);
}
