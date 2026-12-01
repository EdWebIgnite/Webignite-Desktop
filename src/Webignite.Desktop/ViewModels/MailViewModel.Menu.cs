using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Desktop.ViewModels;

// More on the right-click menu of a mail: open it in a tab or window of its own, write to the sender, copy their
// address, open or add their client, make a to-do of it, save it as a file, select everything.
public partial class MailViewModel
{
    /// <summary>Puts text on the clipboard; the view hands this in, as the clipboard belongs to the window.</summary>
    public Func<string, Task>? CopyText { get; set; }

    /// <summary>Asks where to save a file (the app's own Save box) and returns the path, or null.</summary>
    public Func<string, Task<string?>>? AskSavePath { get; set; }

    /// <summary>Selects every row in the list; the view hands this in.</summary>
    public Action? SelectAll { get; set; }

    private IEnumerable<MailMenuItem> MoreForOne(MailSummary mail)
    {
        yield return new("Open in a new tab", () =>
        {
            services.Go.MailInNewTab(mail);
            return Task.CompletedTask;
        }) { Icon = "Tiles" };
        yield return new("Open in a new window", () =>
        {
            services.Go.MailInNewWindow(mail);
            return Task.CompletedTask;
        }) { Icon = "NewWindow" };
        // About the other person: the sender, or for a mail I sent, each person it went to (the first few). Never me.
        foreach (var from in AddressBook.Others(mail, services.Store.ListMailAccounts().Select(a => a.Address)).Take(3))
        {
            yield return MailMenuItem.Separator;
            var who = string.IsNullOrWhiteSpace(from.Name) ? from.Address : from.Name!;
            yield return new($"Write to {who}", () =>
            {
                services.Go.WriteMail([new MailPerson(from.Name, from.Address)]);
                return Task.CompletedTask;
            }) { Icon = "Send" };
            yield return new("Copy email address", () => CopyText?.Invoke(from.Address) ?? Task.CompletedTask);
            var client = ClientMail.For(services.Clients.List(), from.Address);
            yield return client is not null
                ? new($"Open {client.Name}", () =>
                {
                    services.Go.Client(client);
                    return Task.CompletedTask;
                }) { Icon = "Clients" }
                : new($"Add {who} as a client", () =>
                {
                    AddClientFrom(from, who);
                    return Task.CompletedTask;
                }) { Icon = "Clients" };
            if (client is not null)
                yield return new($"New quote for {client.Name}", () =>
                {
                    services.Go.NewDocumentFor(client, Webignite.Core.Documents.DocumentKind.Quote);
                    return Task.CompletedTask;
                }) { Icon = "Quotes" };
            var person = ContactRules.WithEmail(services.Contacts.List(), from.Address);
            yield return person is not null
                ? new($"Open {person.Name} in Contacts", () =>
                {
                    services.Go.Person(person.Id);
                    return Task.CompletedTask;
                }) { Icon = "Contacts" }
                : new($"Add {who} to Contacts", () =>
                {
                    AddPersonFrom(from, client);
                    return Task.CompletedTask;
                }) { Icon = "Contacts" };
        }
        yield return MailMenuItem.Separator;
        if (!mail.Answered && mail.From is not null)
            yield return new("No reply needed", () =>
            {
                services.NoReplyNeeded(mail);
                return Task.CompletedTask;
            }) { Icon = "Check" };
        yield return new("Make a task of it", () =>
        {
            MakeTodo(mail);
            return Task.CompletedTask;
        }) { Icon = "Todo" };
        var projects = Webignite.Core.Projects.ProjectRules.Listed(services.Projects.Projects(), showDone: false);
        if (projects.Count > 0)
            yield return new("Make a task in a project") { Icon = "Projects", Items = [.. projects.Select(p => new MailMenuItem(p.Name, () =>
            {
                AddToProject(mail, p);
                return Task.CompletedTask;
            }))] };
        yield return new("Make a trip leg from this mail") { Icon = "Plane", Items = TripMenu(mail) };
        if (OpenReader(mail) is { CanOfferMeeting: true } reader)
            yield return new("Add to the diary…", () =>
            {
                reader.OfferMeetingCommand.Execute(null);
                return Task.CompletedTask;
            }) { Icon = "Calendar" };
        yield return new("Save as a file…", () => SaveAsFile(mail)) { Icon = "Download" };
    }

    internal MailReaderViewModel? OpenReaderOf(MailSummary mail) => OpenReader(mail);

    /// <summary>The reader, when it has this mail open.</summary>
    private MailReaderViewModel? OpenReader(MailSummary mail) =>
        Reader is { } reader && reader.Summary.AccountId == mail.AccountId && reader.Summary.Folder == mail.Folder && reader.Summary.Uid == mail.Uid ? reader : null;

    // The trips coming up, then a new trip, each making a leg read from the mail (Trips.FromBooking) to check on Trips.
    private List<MailMenuItem> TripMenu(MailSummary mail)
    {
        var items = Webignite.Core.Travel.Trips.Upcoming(services.Settings.Trips, DateOnly.FromDateTime(DateTime.Today))
            .Select(trip => new MailMenuItem(trip.Name, () =>
            {
                MakeLeg(mail, trip.Id);
                return Task.CompletedTask;
            }))
            .ToList();
        if (items.Count > 0)
            items.Add(MailMenuItem.Separator);
        items.Add(new("A new trip", () =>
        {
            MakeLeg(mail, null);
            return Task.CompletedTask;
        }));
        return items;
    }

    private void MakeLeg(MailSummary mail, string? tripId)
    {
        var leg = Webignite.Core.Travel.Trips.FromBooking(string.IsNullOrWhiteSpace(mail.Subject) ? "Booking" : mail.Subject, OpenReader(mail)?.BodyText ?? "",
            mail.From is { } from ? (string.IsNullOrWhiteSpace(from.Name) ? from.Address : from.Name) : null, DateOnly.FromDateTime(mail.Date.LocalDateTime));
        TripLegs.AddLeg(services, tripId, leg with { MailId = mail.MessageId });
    }

    // The sender as a new person, with their client when their address or website is a client's, opened to check.
    private void AddPersonFrom(MailPerson from, Client? client)
    {
        var (saved, _) = services.Contacts.Save(ContactRules.FromSender(from.Name, from.Address, client, Person.NewId(), DateTimeOffset.UtcNow));
        if (saved is not null)
            services.Go.Person(saved.Id);
    }

    private void AddClientFrom(MailPerson from, string who)
    {
        var client = services.Clients.Add(who);
        services.Clients.Change(client.Id, c => c with { Email = from.Address, ContactPerson = string.IsNullOrWhiteSpace(from.Name) ? null : from.Name });
        if (services.Clients.Get(client.Id) is { } saved)
            services.Go.Client(saved);
    }

    // A task in a project, or a to-do in My tasks, due when the mail asks (MailTaskPart); the note offers Undo.
    private void AddToProject(MailSummary mail, Webignite.Core.Projects.Project project) => TaskPart.AddToProject(mail, project);

    internal void MakeTodo(MailSummary mail) => TaskPart.MakeTodo(mail);

    // The whole mail as an .eml file, which Outlook and other mail programs open.
    private async Task SaveAsFile(MailSummary mail)
    {
        if (AskSavePath is null || accounts.FirstOrDefault(a => a.Id == mail.AccountId) is not { } account)
            return;
        var name = Webignite.Core.Files.FileNames.Safe(string.IsNullOrWhiteSpace(mail.Subject) ? "Mail" : mail.Subject) + ".eml";
        if (await AskSavePath(name) is not { } path)
            return;
        await Run(async () =>
        {
            var message = await services.Mail.GetMessageAsync(account, mail.Folder, mail.Uid);
            await File.WriteAllBytesAsync(path, message);
        });
        Status = $"Saved {Path.GetFileName(path)}.";
    }

    /// <summary>Marks every mail in a folder read, from its right-click menu.</summary>
    public async Task MarkFolderRead(FolderNodeViewModel folder)
    {
        if (!folder.IsRealFolder)
            return;
        var unread = services.Store.ListMailSummaries(folder.Mailbox.Id, folder.Path, 5000).Where(m => !m.Seen).ToList();
        if (unread.Count == 0)
            return;
        var updated = new List<MailSummary>();
        await Run(async () => updated.AddRange(await services.Mail.MarkAsync(folder.Mailbox, unread, MailMark.Read, true)), quiet: true);
        Updated(updated);
        Reload();
    }
}
