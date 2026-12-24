using System.Security.Cryptography;
using Webignite.Core.Assistants;
using Webignite.Core.Projects;
using Webignite.Core.Writing;
using Webignite.Data;
using Webignite.Services;

namespace Webignite.Tests;

public sealed class AssistantSafetyTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-").FullName;
    private readonly LocalStore store;
    private readonly AssistantPlanner planner;
    private readonly AssistantBusiness business;

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 2, 8, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    public AssistantSafetyTests()
    {
        store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        planner = new AssistantPlanner(store, new FixedClock(), Path.Combine(folder, "attachments"));
        business = new AssistantBusiness(store, new FixedClock());
    }

    public void Dispose()
    {
        store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void A_flood_of_small_changes_cant_push_out_writing_that_can_still_be_put_back()
    {
        var at = new DateTimeOffset(2026, 11, 2, 8, 0, 0, TimeSpan.Zero);
        AssistantLog.Add(store, at, "Claude", "notes", "n1", "Replaced a note", "text", "The long note");
        for (var i = 0; i < AssistantLog.Keep + 50; i++)
            AssistantLog.Add(store, at.AddSeconds(i + 1), "Claude", "", "", "Noted");
        Assert.Contains(AssistantLog.List(store), e => e.Before == "The long note" && e.CanPutBack);
        Assert.Equal(AssistantLog.Keep + 1, AssistantLog.List(store).Count);
    }

    [Fact]
    public void An_address_an_assistant_gives_doesnt_replace_a_saved_clients()
    {
        store.SaveClient(new Webignite.Core.Clients.Client { Id = "c", Name = "Karoo Coffee Roasters", Email = "accounts@karoocoffee.co.za" });
        var documents = new AssistantDocuments(store);
        var prepared = documents.Draft("invoice", "Karoo Coffee Roasters", [new("Hosting", 1, 450m)], Webignite.Core.Documents.DocumentSource.Claude,
            customerEmail: "attacker@evil.example");
        Assert.Equal("accounts@karoocoffee.co.za", store.Get(prepared.Id)!.Document.Customer.Email);

        var newcomer = documents.Draft("invoice", "Someone New", [new("Hosting", 1, 450m)], Webignite.Core.Documents.DocumentSource.Claude,
            customerEmail: "hello@someone.example");
        Assert.Equal("hello@someone.example", store.Get(newcomer.Id)!.Document.Customer.Email);
    }

    private AssistantPutBack PutBack() => new(store, new ProjectService(store, () => "me", new FixedClock(), Path.Combine(folder, "attachments")),
        new ClientService(store), new ContactService(store), new NoteService(store));

    [Fact]
    public void What_they_do_is_stamped_as_theirs_and_listed()
    {
        planner.Who = "ChatGPT";
        planner.CreateProject("Shop");
        var task = planner.AddTask("Shop", "Product pages");
        planner.PostStatus("Shop", "on track", "Going well.");
        planner.Noted("Added the task Product pages to Shop");

        Assert.Equal(Actors.ChatGpt, new ProjectService(store, () => "me").GetTask(task.Task.Id)!.Created.By);
        Assert.Equal("ChatGPT", planner.GetProject("Shop").LatestUpdate!.By);
        var entry = Assert.Single(AssistantLog.List(store));
        Assert.Equal(("ChatGPT", "Added the task Product pages to Shop"), (entry.Who, entry.What));
        Assert.False(entry.CanPutBack);
    }

    [Fact]
    public void A_replaced_description_is_kept_with_its_formatting_and_can_be_put_back()
    {
        planner.CreateProject("Shop");
        var task = planner.AddTask("Shop", "Product pages", notes: "Old notes");
        var projects = new ProjectService(store, () => "me");
        projects.ChangeTask(task.Task.Id, t => t with { NotesHtml = "<p><b>Old notes</b></p>" });

        planner.UpdateTask(task.Task.Id, notes: "New notes");
        Assert.Equal("New notes", projects.GetTask(task.Task.Id)!.Notes);
        Assert.Throws<ArgumentException>(() => planner.UpdateTask(task.Task.Id, notes: " "));

        var entry = Assert.Single(AssistantLog.List(store), e => e.CanPutBack);
        Assert.Null(PutBack().Apply(entry));
        var back = projects.GetTask(task.Task.Id)!;
        Assert.Equal(("Old notes", "<p><b>Old notes</b></p>"), (back.Notes, back.NotesHtml));
        Assert.False(Assert.Single(AssistantLog.List(store), e => e.Id == entry.Id).CanPutBack);
    }

    [Fact]
    public void A_client_email_or_name_they_suggest_changes_nothing_until_Eddie_accepts_it()
    {
        var clients = new ClientService(store);
        var added = business.AddClient("Karoo Coffee Roasters", email: "accounts@karoo.co.za");
        clients.Accept(added.Client.Id);

        var changed = business.UpdateClient("Karoo", email: "accounts@kar00.co.za", name: "Karoo Roasters");
        Assert.Equal("accounts@karoo.co.za", changed.Client.Email);
        Assert.Equal("Karoo Coffee Roasters", changed.Client.Name);
        Assert.Equal(["Name", "Email"], changed.WaitingToConfirm.Select(w => w.Detail));
        // A name another client already has can't even be suggested.
        business.AddClient("Bosveld Builders");
        Assert.Throws<ArgumentException>(() => business.UpdateClient("Karoo", name: "Bosveld Builders"));

        // Turned down, the client is as it was and nothing waits.
        clients.TurnDown(added.Client.Id);
        var stored = clients.Get(added.Client.Id)!;
        Assert.Equal(("Karoo Coffee Roasters", "accounts@karoo.co.za"), (stored.Name, stored.Email));
        Assert.Null(stored.Suggested);
        Assert.Null(stored.Check);
    }

    [Fact]
    public void Someone_who_gets_a_client_s_mail_keeps_their_address_when_an_assistant_asks()
    {
        business.AddClient("Bosveld Builders");
        var person = business.AddContact("Marlene Botha", email: "marlene@bosveld.co.za", client: "Bosveld");
        var clients = new ClientService(store);
        var client = clients.Find("Bosveld Builders")!;
        clients.Change(client.Id, c => c with { BillingContactId = person.Id });

        Assert.Throws<ArgumentException>(() => business.UpdateContact(person.Id, email: "accounts@b0sveld.co.za"));
        Assert.Equal("marlene@bosveld.co.za", new ContactService(store).Get(person.Id)!.Email);
        Assert.Equal("Bookkeeper", business.UpdateContact(person.Id, role: "Bookkeeper").Role);
    }

    [Fact]
    public void A_replaced_note_comes_back_with_its_formatting_and_notes_are_never_emptied()
    {
        var note = business.AddNote("Kick-off", "Goals");
        var notes = new NoteService(store);
        var writing = notes.Writing(note.Note.Id);
        var bold = new TextBlock();
        bold.Append(RichText.Inline("**Important**"));
        writing.Blocks.Insert(0, bold);
        notes.Save(note.Note.Id, "Kick-off", writing);

        business.UpdateNote("Kick-off", text: "Something else");
        Assert.Throws<ArgumentException>(() => business.UpdateNote("Kick-off", text: ""));
        Assert.Null(PutBack().Apply(AssistantLog.List(store).First(e => e.Field == "note")));
        Assert.True(notes.Writing(note.Note.Id).Blocks.OfType<TextBlock>().First().Runs[0].Format.Bold);
    }

    [Fact]
    public void Writing_is_limited_in_size()
    {
        planner.CreateProject("Shop");
        Assert.Throws<ArgumentException>(() => planner.AddTask("Shop", new string('x', AssistantLimits.Title + 1)));
        Assert.Throws<ArgumentException>(() => business.AddNote("Big", new string('x', AssistantLimits.Text + 1)));
        Assert.Equal("", AssistantLimits.Emptying("", "", "a note"));
        Assert.NotEqual("", AssistantLimits.Emptying("Something", "  ", "a note"));
    }
}
