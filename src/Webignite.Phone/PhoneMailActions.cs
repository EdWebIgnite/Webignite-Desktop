using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Mail;

namespace Webignite.Phone;

/// <summary>A button on a new mail notification.</summary>
public enum NoteButton
{
    Reply,
    Trash,
    Archive,
    Read,
}

/// <summary>How a notification's button went: done; not done and worth trying again; or not done, with why.</summary>
public sealed record NoteOutcome(bool Done, bool TryAgain = false, string? Problem = null);

/// <summary>
/// What the buttons on a new mail notification do, without Ignis being opened. Run in the background by the Android
/// app, which tries again while there's no signal.
/// </summary>
public static class PhoneMailActions
{
    private const string ThirdName = "phone-note-button";

    /// <summary>Android shows three buttons at most: Reply, Delete, and this one, Archive or Mark read, picked in Settings.</summary>
    public static NoteButton Third(PhoneServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.Store.GetSetting<string>(ThirdName) == nameof(NoteButton.Read) ? NoteButton.Read : NoteButton.Archive;
    }

    public static void SetThird(PhoneServices services, NoteButton button)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Store.SetSetting(ThirdName, button.ToString());
    }

    public static IReadOnlyList<NoteButton> Buttons(PhoneServices services) => [NoteButton.Reply, NoteButton.Trash, Third(services)];

    public static string Label(NoteButton button) => button switch
    {
        NoteButton.Reply => "Reply",
        NoteButton.Trash => "Delete",
        NoteButton.Archive => "Archive",
        _ => "Mark read",
    };

    public static async Task<NoteOutcome> RunAsync(PhoneServices services, MailTarget target, NoteButton button, string? words, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(target);
        // The mailbox was taken off the phone, or the mail filed from somewhere else, since the notification came.
        if (services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == target.AccountId) is not { } account
            || target.Uid is not { } uid || services.Store.GetMailSummary(account.Id, target.Folder, uid) is not { } mail)
            return new NoteOutcome(false, Problem: "That mail is no longer in the inbox.");
        if (button == NoteButton.Reply)
            return await ReplyAsync(services, account, mail, words ?? "", cancel);
        try
        {
            await services.MailAsync(async service =>
            {
                // The unread counts in Mailboxes follow, as they do for what is done in the app.
                if (button == NoteButton.Read)
                {
                    await service.MarkAsync(account, [mail], MailMark.Read, true, cancel);
                    services.Recount(account.Id, MailFolders.ReadChange([mail], read: true));
                }
                else if (button is NoteButton.Archive or NoteButton.Trash)
                {
                    var moved = button == NoteButton.Archive ? await service.ArchiveAsync(account, [mail], cancel) : await service.DeleteAsync(account, [mail], cancel);
                    services.Recount(account.Id, MailFolders.MoveChange([mail], moved));
                }
            });
            return new NoteOutcome(true);
        }
        catch (MailException e)
        {
            return new NoteOutcome(false, TryAgain: true, e.Message);
        }
    }

    // Sent once and never tried again by itself, as it may have gone: a reply that didn't go is kept in Drafts.
    private static async Task<NoteOutcome> ReplyAsync(PhoneServices services, MailAccount account, MailSummary mail, string words, CancellationToken cancel)
    {
        if (words.Trim().Length == 0)
            return new NoteOutcome(true);
        byte[] mime;
        try
        {
            mime = await services.ReadMailAsync(account, mail.Folder, mail.Uid, cancel);
        }
        catch (MailException e)
        {
            return new NoteOutcome(false, TryAgain: true, e.Message);
        }
        var own = services.Store.ListMailAccounts().Select(a => a.Address).ToList();
        var reply = MailComposer.Reply(mime, account, own, all: false) with { Body = words.Trim() + PhoneWriting.Starting(account.Signature) };
        try
        {
            await services.MailAsync(service => service.SendAsync(account, MailComposer.Build(reply, account, mime), mail, cancel: cancel));
        }
        catch (MailMayHaveGoneException e)
        {
            return new NoteOutcome(false, Problem: e.Message);
        }
        catch (MailException e)
        {
            try
            {
                await services.MailAsync(service => service.SaveDraftAsync(account, MailComposer.Build(reply, account, mime), cancel: cancel));
                return new NoteOutcome(false, Problem: e.Message + " Your reply is kept in Drafts.");
            }
            catch (MailException)
            {
                // Said in full, so what was typed isn't lost with it.
                return new NoteOutcome(false, Problem: e.Message + " It couldn't be kept in Drafts either. You wrote: " + words.Trim());
            }
        }
        try
        {
            await services.MailAsync(service => service.MarkAsync(account, [mail], MailMark.Read, true, cancel));
        }
        catch (MailException e)
        {
            PhoneBackground.Note("Marking an answered mail read", e);
        }
        return new NoteOutcome(true);
    }
}
