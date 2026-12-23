using Webignite.Core.Clients;
using Webignite.Core.Mail;

namespace Webignite.Desktop;

/// <summary>
/// Haven't been in touch: people with a Keep in touch choice not mailed or met for that long (<see cref="PeopleNotes"/>),
/// for Overview, the morning sweep and My day. Write a mail opens a short note in Mail (nothing is sent until Send);
/// Snooze 2 weeks keeps them off the list for a fortnight, with Undo. Reads nothing when nobody has a choice, so it
/// costs nothing until it is used.
/// </summary>
public static class KeepInTouch
{
    /// <summary>How far back mail and meetings are read for "last in touch": a year covers the longest choice.</summary>
    private const int LookBackDays = 400;

    /// <summary>Everyone due to be in touch with today, longest ago first.</summary>
    public static IReadOnlyList<TouchDue> Find(AppServices services, DateOnly today)
    {
        // Read as stored, so looking never makes contacts from the clients (ContactService.List does that once, on Contacts).
        var people = services.Store.ListContacts().Where(p => p.KeepInTouchMonths > 0).ToList();
        if (people.Count == 0)
            return [];
        var lastOf = LastInTouch(services, people, today);
        return PeopleNotes.Due(people, p => lastOf.GetValueOrDefault(p.Id), today);
    }

    /// <summary>When each of these people was last in touch, by their id (missing for never), from mail kept on this PC, what the mail servers said (<see cref="MailBeyond"/>) and the diaries.</summary>
    public static Dictionary<string, DateOnly?> LastInTouch(AppServices services, IReadOnlyList<Person> people, DateOnly today)
    {
        var mail = new List<MailSummary>();
        foreach (var account in services.Store.ListMailAccounts())
            foreach (var folder in services.Store.ListMailFolders(account.Id).Where(f => f.Role is not (FolderRole.Drafts or FolderRole.Junk or FolderRole.Trash)))
                mail.AddRange(services.Store.ListMailSummaries(account.Id, folder.Path, 2000));
        var meetings = services.Store.ListEvents(today.AddDays(-LookBackDays), today);
        var asked = services.Settings.TouchSeen.ToDictionary(s => s.PersonId, s => s.Last);
        return people.ToDictionary(p => p.Id, p => MailAsks.Later(PeopleNotes.LastInTouch(p, mail, meetings, today), asked.GetValueOrDefault(p.Id)));
    }

    /// <summary>Opens a short note to them in Mail. Returns a problem to show, or null; nothing is sent.</summary>
    public static string? WriteTo(AppServices services, Person person)
    {
        if (services.Drafts.EverydayMailbox is not { } mailbox)
            return MailDrafts.NoMailbox;
        var (subject, body) = PeopleNotes.TouchMail(person);
        return services.Drafts.Open(new MailDraft(mailbox, person.Email, subject, body)
        {
            NoAddress = $"Contacts has no email address for {person.Name}. Type it in To.",
        }) ? null : MailDrafts.AnotherOpen;
    }

    /// <summary>Keeps them off Haven't been in touch for two weeks, with Undo.</summary>
    public static void Snooze(AppServices services, string personId, DateOnly today)
    {
        var before = services.Contacts.Get(personId)?.TouchSnoozedUntil;
        if (services.Contacts.Change(personId, p => p with { TouchSnoozedUntil = today.AddDays(PeopleNotes.SnoozeDays) }) is not { } snoozed)
            return;
        services.OfferUndo($"{snoozed.Name} snoozed for 2 weeks", () => services.Contacts.Change(personId, p => p with { TouchSnoozedUntil = before }));
    }
}
