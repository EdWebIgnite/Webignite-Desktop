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

    /// <summary>Asks where to save an attachment, given its name. Null when it was cancelled.</summary>
    public Func<string, Task<string?>>? AskSaveFile { get; set; }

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
            }) { Icon = "Check", Main = true };
        yield return new("Make a task…", () =>
        {
            MakeTodo(mail);
            return Task.CompletedTask;
        }) { Icon = "Todo", Main = true };
        var projects = Webignite.Core.Projects.ProjectRules.Listed(services.Projects.Projects(), showDone: false);
        if (projects.Count > 0)
            yield return new("Make a task in a project") { Icon = "Projects", Main = true, Items = [.. projects.Select(p => new MailMenuItem(p.Name, () =>
            {
                AddToProject(mail, p);
                return Task.CompletedTask;
            }))] };
        if (FeedbackItems(mail) is { Count: > 0 } asked)
            yield return new("This is feedback for") { Icon = "Like", Items = asked, Main = true };
        if (OpenReader(mail) is { CanOfferMeeting: true } reader)
            yield return new("Add to the diary…", () =>
            {
                reader.OfferMeetingCommand.Execute(null);
                return Task.CompletedTask;
            }) { Icon = "Calendar" };
        // In the list a drag moves the mail, so its subject is copied from here.
        if (!string.IsNullOrWhiteSpace(mail.Subject) && CopyText is { } copy)
            yield return new("Copy the subject", () => copy(mail.Subject)) { Icon = "Copy" };
        yield return new("Save as a file…", () => SaveAsFile(mail)) { Icon = "Download" };
    }

    // The times a client was asked how it went that still wait for a reply, this sender's own first.
    internal List<MailMenuItem> FeedbackItems(MailSummary mail)
    {
        if (!services.Settings.Features.Has(Webignite.Core.Layout.Feature.Feedback))
            return [];
        var client = mail.From is { } from ? ClientMail.For(services.Clients.List(), from.Address) : null;
        return [.. Webignite.Core.Projects.ProjectFeedback.Waiting(services.Projects.Projects(), client?.Id).Take(12).Select(w =>
            new MailMenuItem(w.Ask.AboutId is null ? w.Project.Name : $"{w.Ask.About}, {w.Project.Name}", () =>
            {
                FeedbackMail.Link(services, w.Project, w.Ask, mail);
                return Task.CompletedTask;
            }))];
    }

    internal MailReaderViewModel? OpenReaderOf(MailSummary mail) => OpenReader(mail);

    /// <summary>The reader, when it has this mail open.</summary>
    private MailReaderViewModel? OpenReader(MailSummary mail) =>
        Reader is { } reader && reader.Summary.AccountId == mail.AccountId && reader.Summary.Folder == mail.Folder && reader.Summary.Uid == mail.Uid ? reader : null;

    // The sender as a new person, with their client when their address or website is a client's, opened to check.
    private void AddPersonFrom(MailPerson from, Client? client)
    {
        var (saved, _) = services.Contacts.Save(ContactRules.FromSender(from.Name, from.Address, client, Person.NewId(), DateTimeOffset.UtcNow));
        if (saved is not null)
            services.Go.Person(saved.Id);
    }

    internal void AddClientFrom(MailPerson from, string who)
    {
        // One with that name is there already, only without this address: it gets the address instead of a twin.
        var known = ClientDirectory.Find(services.Clients.List(), who);
        var client = known ?? services.Clients.Add(who);
        services.Clients.Change(client.Id, c => c with
        {
            Email = string.IsNullOrWhiteSpace(c.Email) ? from.Address : c.Email,
            ContactPerson = !string.IsNullOrWhiteSpace(c.ContactPerson) || string.IsNullOrWhiteSpace(from.Name) ? c.ContactPerson : from.Name,
        });
        if (known is not null)
            SetStatus(string.IsNullOrWhiteSpace(known.Email) ? $"{known.Name} is a client already, so {from.Address} was added to them."
                : $"{known.Name} is a client already, with the address {known.Email}. Add {from.Address} on their page if it is theirs too.", false);
        if (services.Clients.Get(client.Id) is { } saved)
            services.Go.Client(saved);
    }

    // The New task panel for the mail, due when it asks (MailTaskPart), in the project picked or where the panel suggests.
    private void AddToProject(MailSummary mail, Webignite.Core.Projects.Project project) => TaskPart.Ask(mail, project.Id);

    internal void MakeTodo(MailSummary mail) => TaskPart.Ask(mail);

    // The whole mail as an .eml file, which Outlook and other mail programs open.
    private async Task SaveAsFile(MailSummary mail)
    {
        if (AskSavePath is null || accounts.FirstOrDefault(a => a.Id == mail.AccountId) is not { } account)
            return;
        var name = Webignite.Core.Files.FileNames.Safe(string.IsNullOrWhiteSpace(mail.Subject) ? "Mail" : mail.Subject) + ".eml";
        if (await AskSavePath(name) is not { } path)
            return;
        try
        {
            if (await Run(async () => await File.WriteAllBytesAsync(path, await services.Mail.GetMessageAsync(account, mail.Folder, mail.Uid)), quiet: true))
                SetStatus($"Saved {Path.GetFileName(path)}.", false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Couldn't save {Path.GetFileName(path)}: {e.Message}", true);
        }
    }

    /// <summary>Marks every mail in a folder read, from its right-click menu.</summary>
    public async Task MarkFolderRead(FolderNodeViewModel folder)
    {
        if (!folder.IsRealFolder)
            return;
        // On the server, as a folder can hold more unread mail than this PC keeps.
        var updated = new List<MailSummary>();
        await Run(async () => updated.AddRange(await services.Mail.MarkAllReadAsync(folder.Mailbox, folder.Path)), quiet: true);
        Updated(updated);
        Reload();
    }
}
