using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Projects;
using Webignite.Core.Sync;
using Webignite.Data;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>Quotes, invoices, clients, contacts and chat going between the two PCs through the real sync server, in memory.</summary>
public sealed class FinanceSyncTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-finance-sync-").FullName;
    private readonly WebApplicationFactory<Program> server;
    private readonly List<IDisposable> made = [];

    public FinanceSyncTests()
    {
        server = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Webignite:Database"] = Path.Combine(folder, "server.db"),
                ["Webignite:SignInPerMinute"] = "1000",
            }));
        });
    }

    public void Dispose()
    {
        foreach (var thing in Enumerable.Reverse(made))
            thing.Dispose();
        server.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private sealed record Pc(LocalStore Store, AccountClient Account, SyncService Sync);

    private Pc NewPc(string name, string myName)
    {
        var store = new LocalStore(Path.Combine(folder, name + ".db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        made.Add(store);
        store.SetSetting("team", ProjectRules.Ensure(new TeamSettings(), myName));
        var account = new AccountClient(store, new MemorySecretStore(), server.Server.CreateHandler());
        made.Add(account);
        Assert.Null(account.UseServer("http://localhost"));
        var sync = new SyncService(store, account);
        made.Add(sync);
        return new Pc(store, account, sync);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private async Task<(Pc Owner, Pc Member)> TwoPcs()
    {
        var owner = NewPc("eddie", "Eddie");
        Assert.True((await owner.Account.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, Cancel)).Worked);
        var invite = await owner.Account.InviteAsync(Cancel);
        var member = NewPc("jaco", "Jaco");
        Assert.True((await member.Account.SignUpAsync("jaco@webignite.co.za", "fynbos table mountain", null, invite.Value!.Code, Cancel)).Worked);
        // The owner's PC goes first, so both know who's who.
        await Sync(owner);
        await Sync(member);
        return (owner, member);
    }

    private static async Task Sync(Pc pc)
    {
        var result = await pc.Sync.SyncAsync(Cancel);
        Assert.True(result.Worked, result.Problem);
    }

    private static StoredDocument Quote(string customer) => new()
    {
        Id = StoredDocument.NewId(),
        Document = Samples.Completed(Samples.NewInvoice() with { Kind = DocumentKind.Quote, Customer = new Customer { Name = customer } }),
    };

    [Fact]
    public async Task Changes_made_on_both_pcs_to_one_client_and_one_quote_are_all_kept()
    {
        var (owner, member) = await TwoPcs();
        var quote = owner.Store.Save(Quote("Karoo Coffee Roasters"));
        owner.Store.SaveClient(new Client { Id = "karoo", Name = "Karoo Coffee Roasters", Phone = "021 555 0101" });
        await Sync(owner);
        await Sync(member);

        // Both change the same records before either syncs, one a phone number and a reference, the other the notes and a line.
        owner.Store.SaveClient(owner.Store.GetClient("karoo")! with { Phone = "082 000 0000" });
        owner.Store.Update(quote.Id, d => d with { Document = d.Document with { Reference = "PO 77" } });
        member.Store.SaveClient(member.Store.GetClient("karoo")! with { Notes = "Closed on Mondays" });
        member.Store.Update(quote.Id, d => d with { Document = d.Document with { Lines = [Samples.Priced("Logo", 1, 900m)] } });
        await Sync(owner);
        await Sync(member);
        await Sync(owner);

        foreach (var pc in new[] { owner, member })
        {
            var client = pc.Store.GetClient("karoo")!;
            Assert.Equal(("082 000 0000", "Closed on Mondays"), (client.Phone, client.Notes));
            var document = pc.Store.Get(quote.Id)!.Document;
            Assert.Equal(("PO 77", "Logo"), (document.Reference, document.Lines[0].Description));
        }
        // Agreed on both sides: nothing goes round again.
        Assert.Equal(0, (await owner.Sync.SyncAsync(Cancel)).Changed);
        Assert.Equal(0, (await member.Sync.SyncAsync(Cancel)).Changed);
    }

    [Fact]
    public async Task A_payment_taken_back_on_one_pc_is_taken_back_on_the_other()
    {
        var (owner, member) = await TwoPcs();
        var paid = owner.Store.Save(Samples.InXero("7") with { Settled = new SettledState { As = Settlement.Paid, On = DateTimeOffset.UtcNow.AddDays(-2) } });
        await Sync(owner);
        await Sync(member);
        Assert.NotNull(member.Store.Get(paid.Id)!.Settled);

        owner.Store.Update(paid.Id, d => d with { Settled = null });
        await Sync(owner);
        await Sync(member);
        await Sync(owner);
        Assert.Null(member.Store.Get(paid.Id)!.Settled);
        Assert.Null(owner.Store.Get(paid.Id)!.Settled);
    }

    [Fact]
    public async Task A_phone_takes_only_the_kinds_it_shows_and_sends_nothing_back()
    {
        var (owner, _) = await TwoPcs();
        var quote = owner.Store.Save(Quote("Karoo Coffee Roasters"));
        owner.Store.SaveClient(new Client { Id = "karoo", Name = "Karoo Coffee Roasters", Phone = "021 555 0101" });
        owner.Store.SaveEntry(new Webignite.Core.Finance.MoneyEntry
            { Id = Webignite.Core.Finance.MoneyEntry.NewId(), Kind = Webignite.Core.Finance.EntryKind.Expense, Date = Samples.Today, Amount = 349.99m, Party = "Adobe" });
        await Sync(owner);

        // The phone signs in from the owner's PC and reads quotes, invoices and clients only.
        var code = (await owner.Account.PairPhoneAsync(Cancel)).Value!;
        var (handover, _) = Webignite.Core.Phone.PhoneSignIn.Open(code.Payload, code.Code, DateTimeOffset.UtcNow);
        var phoneStore = new LocalStore(Path.Combine(folder, "phone.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        made.Add(phoneStore);
        var phoneAccount = new AccountClient(phoneStore, new MemorySecretStore(), server.Server.CreateHandler());
        made.Add(phoneAccount);
        Assert.True((await phoneAccount.SignInFromPcAsync(handover! with { ServerAddress = "http://localhost" }, "Ignis on a phone", Cancel)).Worked);
        var phone = new SyncService(phoneStore, phoneAccount) { OnlyTakes = new HashSet<string> { SyncKinds.Document, SyncKinds.Client } };
        made.Add(phone);

        var first = await phone.SyncAsync(Cancel);
        Assert.True(first.Worked, first.Problem);
        Assert.Equal(0, first.Sent);
        Assert.Equal("Karoo Coffee Roasters", phoneStore.Get(quote.Id)!.Document.Customer.Name);
        Assert.Equal("021 555 0101", phoneStore.GetClient("karoo")!.Phone);
        Assert.Empty(phoneStore.ListAllEntries());

        // Something changed on the phone never leaves it.
        phoneStore.SaveClient(phoneStore.GetClient("karoo")! with { Phone = "082 000 0000" });
        phoneStore.SaveClient(new Client { Id = "phone-only", Name = "Made on the phone" });
        Assert.Equal(0, (await phone.SyncAsync(Cancel)).Sent);
        await Sync(owner);
        Assert.Equal("021 555 0101", owner.Store.GetClient("karoo")!.Phone);
        Assert.Null(owner.Store.GetClient("phone-only"));

        // A kind skipped before comes in once it's taken and the phone starts over.
        phone.StartOver();
        var reading = new SyncService(phoneStore, phoneAccount) { OnlyTakes = new HashSet<string> { SyncKinds.Document, SyncKinds.Client, SyncKinds.Entry } };
        made.Add(reading);
        Assert.True((await reading.SyncAsync(Cancel)).Worked);
        Assert.Equal("Adobe", Assert.Single(phoneStore.ListAllEntries()).Party);

        // Signed out, the phone lets go of it all, and none of it reads as deleted.
        phoneStore.ForgetBusiness();
        Assert.Null(phoneStore.Get(quote.Id));
        Assert.Null(phoneStore.GoneAt(SyncKinds.Document, quote.Id));
        reading.StartOver();
        Assert.True((await reading.SyncAsync(Cancel)).Worked);
        Assert.NotNull(phoneStore.Get(quote.Id));
    }

    [Fact]
    public async Task My_own_tasks_reach_my_phone_only_and_never_show_on_my_partners_pc()
    {
        var (owner, member) = await TwoPcs();
        var me = owner.Store.GetSetting<TeamSettings>("team")!.Me!.Id;
        var stamp = new Stamp(me, DateTimeOffset.UtcNow);
        var own = owner.Store.SaveProject(new Project { Id = "own", Name = "Website rebuild", Created = stamp, Changed = stamp });
        owner.Store.SaveProjectTask(new ProjectTask { Id = "t1", ProjectId = own.Id, Title = "Send Kendal the sitemap", Due = Samples.Today, Created = stamp, Changed = stamp });
        var todo = owner.Store.SaveTask(new Webignite.Core.Tasks.TaskItem { Id = "todo1", Title = "Phone the bank" });
        owner.Store.SaveTask(new Webignite.Core.Tasks.TaskItem { Id = "todo2", Title = "Already done", Done = true });

        // The phone signs in from the owner's PC; it reads the team and my tasks.
        var code = (await owner.Account.PairPhoneAsync(Cancel)).Value!;
        var (handover, _) = Webignite.Core.Phone.PhoneSignIn.Open(code.Payload, code.Code, DateTimeOffset.UtcNow);
        var phoneStore = new LocalStore(Path.Combine(folder, "phone.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        made.Add(phoneStore);
        var phoneAccount = new AccountClient(phoneStore, new MemorySecretStore(), server.Server.CreateHandler());
        made.Add(phoneAccount);
        Assert.True((await phoneAccount.SignInFromPcAsync(handover! with { ServerAddress = "http://localhost" }, "Ignis on a phone", Cancel)).Worked);
        var phone = new SyncService(phoneStore, phoneAccount) { OnlyTakes = new HashSet<string> { SyncKinds.Team, SyncKinds.MyWork } };
        made.Add(phone);

        // Until a phone code was shown on a PC, my tasks stay on it.
        await Sync(owner);
        Assert.True((await phone.SyncAsync(Cancel)).Worked);
        Assert.Equal(me, phone.State.Me);
        Assert.Null(phone.MyWorkOf(me));

        // Then they go with each sync, as one record, and only once while nothing changes.
        owner.Sync.SendMyWorkToPhone();
        await Sync(owner);
        Assert.Equal(0, (await owner.Sync.SyncAsync(Cancel)).Sent);
        member.Sync.SendMyWorkToPhone();
        await Sync(member);
        Assert.True((await phone.SyncAsync(Cancel)).Worked);
        // Locked so my partner's PC and the server can't read them; the phone has the key from the PC's code.
        var kept = phone.MyWorkOf(phone.State.Me!)!;
        Assert.Equal("Update Ignis on this phone to see your tasks", Assert.Single(kept.Lines).Title);
        Assert.Null(MyWorkCopies.Open(kept, member.Account.WorkspaceKey));
        var mine = MyWorkCopies.Open(kept, phoneAccount.PersonalKey)!;
        Assert.Equal(["Phone the bank", "Send Kendal the sitemap"], mine.Lines.Select(l => l.Title).Order());
        Assert.Equal("Website rebuild", mine.Lines.Single(l => l.Id == "t1").Where);

        // My partner's PC took nothing of them: not the project, not the task, not the list.
        Assert.Null(member.Store.GetProject(own.Id));
        Assert.DoesNotContain(member.Store.ListProjectTasks(), t => t.Id == "t1");
        Assert.Null(member.Store.GetSetting<Dictionary<string, MyWorkCopy>>(SyncService.MyWorkName));
        Assert.Null(owner.Store.GetSetting<Dictionary<string, MyWorkCopy>>(SyncService.MyWorkName));

        // Ticked off on the PC, it goes from the phone at the next sync.
        owner.Store.SaveTask(todo with { Done = true });
        await Sync(owner);
        Assert.True((await phone.SyncAsync(Cancel)).Worked);
        Assert.Equal("Send Kendal the sitemap", Assert.Single(MyWorkCopies.Open(phone.MyWorkOf(me)!, phoneAccount.PersonalKey)!.Lines).Title);

        // Signed out, the phone lets go of them.
        phoneStore.ForgetBusiness();
        Assert.Null(phone.MyWorkOf(me));
    }

    [Fact]
    public async Task My_calendar_reaches_my_phone_locked_so_my_partners_pc_cannot_read_it()
    {
        var (owner, member) = await TwoPcs();
        var me = owner.Store.GetSetting<TeamSettings>("team")!.Me!.Id;
        var today = DateOnly.FromDateTime(DateTime.Now);
        owner.Store.SaveEvent(new Webignite.Core.Calendar.CalendarEvent
            { Id = "dentist", Title = "Dentist", Date = today.AddDays(2), Start = new TimeOnly(10, 0), Location = "Cape Town" });

        // The code for the phone carries the PC's personal key, and the phone keeps it.
        var code = (await owner.Account.PairPhoneAsync(Cancel)).Value!;
        var (handover, _) = Webignite.Core.Phone.PhoneSignIn.Open(code.Payload, code.Code, DateTimeOffset.UtcNow);
        Assert.Equal(owner.Account.PersonalKey, handover!.PersonalKey);
        var phoneStore = new LocalStore(Path.Combine(folder, "phone.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        made.Add(phoneStore);
        var phoneAccount = new AccountClient(phoneStore, new MemorySecretStore(), server.Server.CreateHandler());
        made.Add(phoneAccount);
        Assert.True((await phoneAccount.SignInFromPcAsync(handover with { ServerAddress = "http://localhost" }, "Ignis on a phone", Cancel)).Worked);
        Assert.Equal(owner.Account.PersonalKey, phoneAccount.PersonalKey);
        var phone = new SyncService(phoneStore, phoneAccount) { OnlyTakes = new HashSet<string> { SyncKinds.Team, SyncKinds.MyCalendar } };
        made.Add(phone);

        owner.Sync.SendMyWorkToPhone();
        await Sync(owner);
        Assert.Equal(0, (await owner.Sync.SyncAsync(Cancel)).Sent);
        Assert.True((await phone.SyncAsync(Cancel)).Worked);
        var copy = phone.MyCalendarOf(me)!;
        Assert.Equal("Dentist", Assert.Single(Webignite.Core.Calendar.MyCalendarCopies.Open(copy, phoneAccount.PersonalKey)!).Title);

        // My partner's PC doesn't keep it, and couldn't open it if it did: it has no personal key of mine.
        await Sync(member);
        Assert.Null(member.Store.GetSetting<Dictionary<string, Webignite.Core.Calendar.MyCalendarCopy>>(SyncService.MyCalendarName));
        Assert.Null(member.Account.PersonalKey);
        Assert.Null(Webignite.Core.Calendar.MyCalendarCopies.Open(copy, member.Account.WorkspaceKey));

        // Signed out, the phone lets go of the calendar and the key.
        phoneStore.ForgetBusiness();
        phoneAccount.ForgetPersonalKey();
        Assert.Null(phone.MyCalendarOf(me));
        Assert.Null(phoneAccount.PersonalKey);
    }

    [Fact]
    public async Task Money_bills_and_retainers_made_on_one_pc_show_on_the_other_and_a_deletion_follows()
    {
        var (owner, member) = await TwoPcs();
        var spend = owner.Store.SaveEntry(new Webignite.Core.Finance.MoneyEntry
            { Id = Webignite.Core.Finance.MoneyEntry.NewId(), Kind = Webignite.Core.Finance.EntryKind.Expense, Date = Samples.Today, Amount = 349.99m, Party = "Adobe" });
        var bill = owner.Store.SaveSupplierBill(new Webignite.Core.Finance.SupplierBill
            { Id = "bill1", Supplier = "xneelo", Total = 1899m, Date = Samples.Today });
        var retainer = owner.Store.SaveRetainer(new Webignite.Core.Retainers.Retainer
            { Id = "ret1", ClientName = "Fynbos Physio", Title = "SEO", Starts = Samples.Today.AddMonths(1), Lines = [Samples.Priced("SEO", 1, 2500m)] });
        await Sync(owner);
        await Sync(member);

        Assert.Equal(349.99m, member.Store.GetEntry(spend.Id)!.Amount);
        Assert.Equal("xneelo", member.Store.GetSupplierBill(bill.Id)!.Supplier);
        Assert.Equal("Fynbos Physio", member.Store.GetRetainer(retainer.Id)!.ClientName);

        // Jaco changes the spend; Eddie deletes the bill. Both reach the other PC.
        member.Store.SaveEntry(member.Store.GetEntry(spend.Id)! with { Category = "Software" });
        owner.Store.DeleteSupplierBill(bill.Id);
        await Sync(member);
        await Sync(owner);
        await Sync(member);
        Assert.Equal("Software", owner.Store.GetEntry(spend.Id)!.Category);
        Assert.Null(member.Store.GetSupplierBill(bill.Id));
    }

    [Fact]
    public async Task A_retainer_s_month_drafted_on_both_pcs_is_one_invoice()
    {
        var (owner, member) = await TwoPcs();
        owner.Store.SaveRetainer(new Webignite.Core.Retainers.Retainer
            { Id = "ret2", ClientName = "Karoo Coffee Roasters", Title = "Hosting", Starts = Samples.Today.AddDays(-Samples.Today.Day + 1), Lines = [Samples.Priced("Hosting", 1, 450m)] });
        await Sync(owner);
        await Sync(member);
        Assert.Equal(1, owner.Store.DraftRetainerInvoices(Samples.Settings, Samples.Today));
        Assert.Equal(1, member.Store.DraftRetainerInvoices(Samples.Settings, Samples.Today));
        await Sync(owner);
        await Sync(member);
        await Sync(owner);
        Assert.Single(owner.Store.List(DocumentKind.Invoice));
        Assert.Single(member.Store.List(DocumentKind.Invoice));
    }

    [Fact]
    public async Task A_quote_client_and_contact_made_on_one_pc_show_on_the_other()
    {
        var (owner, member) = await TwoPcs();
        var quote = owner.Store.Save(Quote("Karoo Coffee Roasters"));
        var client = owner.Store.SaveClient(new Client { Id = Client.NewId(), Name = "Karoo Coffee Roasters", Folder = @"C:\Clients\Karoo" });
        var person = owner.Store.SaveContact(new Person { Id = Person.NewId(), Name = "Thandi Mokoena", ClientId = client.Id, Changed = DateTimeOffset.UtcNow });
        await Sync(owner);
        await Sync(member);

        Assert.Equal("Karoo Coffee Roasters", member.Store.Get(quote.Id)!.Document.Customer.Name);
        Assert.Equal("Karoo Coffee Roasters", member.Store.GetClient(client.Id)!.Name);
        Assert.Equal(client.Id, member.Store.GetContact(person.Id)!.ClientId);
        // The folder is a path on Eddie's PC; it doesn't come along.
        Assert.Null(member.Store.GetClient(client.Id)!.Folder);
    }

    [Fact]
    public async Task A_change_on_the_other_pc_comes_back_without_undoing_that_it_was_emailed_here()
    {
        var (owner, member) = await TwoPcs();
        var quote = owner.Store.Save(Quote("Fynbos Physio"));
        await Sync(owner);
        await Sync(member);

        // Eddie emails it; a moment later Jaco changes the reference on his PC, from his older copy.
        owner.Store.Update(quote.Id, q => q with { Delivery = q.Delivery with { Emailed = DateTimeOffset.UtcNow, EmailedTo = "info@fynbosphysio.co.za" } });
        await Task.Delay(20, Cancel);
        member.Store.Update(quote.Id, q => q with { Document = q.Document with { Reference = "Booking page" } });
        await Sync(owner);
        await Sync(member);
        await Sync(owner);

        foreach (var pc in new[] { owner, member })
        {
            var now = pc.Store.Get(quote.Id)!;
            Assert.Equal("Booking page", now.Document.Reference);
            Assert.NotNull(now.Delivery.Emailed);
            Assert.Equal("info@fynbosphysio.co.za", now.Delivery.EmailedTo);
        }
    }

    [Fact]
    public async Task A_deletion_reaches_the_other_pc_and_a_later_change_there_brings_it_back()
    {
        var (owner, member) = await TwoPcs();
        var draft = owner.Store.Save(Quote("Bosveld Builders"));
        var client = owner.Store.SaveClient(new Client { Id = Client.NewId(), Name = "Bosveld Builders" });
        await Sync(owner);
        await Sync(member);

        owner.Store.DeleteDocument(draft.Id);
        await Sync(owner);
        await Sync(member);
        Assert.Null(member.Store.Get(draft.Id));

        // Deleted on Eddie's PC, then changed later on Jaco's: the change wins, so nothing he did is lost.
        owner.Store.DeleteClient(client.Id);
        await Task.Delay(20, Cancel);
        member.Store.SaveClient(member.Store.GetClient(client.Id)! with { Phone = "012 345 6789" });
        await Sync(owner);
        await Sync(member);
        await Sync(owner);
        Assert.Equal("012 345 6789", owner.Store.GetClient(client.Id)!.Phone);
    }

    [Fact]
    public async Task What_was_deleted_and_put_back_with_undo_stays_on_both_pcs()
    {
        var (owner, member) = await TwoPcs();
        var documents = new DocumentService(owner.Store);
        var clients = new ClientService(owner.Store);
        var contacts = new ContactService(owner.Store);
        var draft = documents.Put(Quote("Bosveld Builders"));
        var client = clients.Add("Bosveld Builders");
        var person = contacts.Save(new Person { Id = Person.NewId(), Name = "Anna Botha", ClientId = client.Id }).Saved!;
        await Sync(owner);
        await Sync(member);

        // Each deleted, then Undo: once before the other PC heard of the deletion, and once after.
        foreach (var heard in new[] { false, true })
        {
            var (goneDraft, goneClient, gonePerson) = (documents.Delete(draft.Id, out _)!, clients.Get(client.Id)!, contacts.Delete(person.Id)!);
            var logins = clients.Delete(client.Id);
            if (heard)
            {
                await Sync(owner);
                await Sync(member);
                Assert.Null(member.Store.Get(draft.Id));
            }
            await Task.Delay(20, Cancel);
            documents.Restore(goneDraft);
            clients.Restore(goneClient, logins);
            contacts.Restore(gonePerson);
            for (var round = 0; round < 3; round++)
            {
                await Sync(owner);
                await Sync(member);
            }

            foreach (var pc in new[] { owner, member })
            {
                Assert.NotNull(pc.Store.Get(draft.Id));
                Assert.NotNull(pc.Store.GetClient(client.Id));
                Assert.NotNull(pc.Store.GetContact(person.Id));
            }
            // Nothing is left to go back and forth.
            Assert.Equal(0, (await owner.Sync.SyncAsync(Cancel)).Sent);
            Assert.Equal(0, (await member.Sync.SyncAsync(Cancel)).Sent);
            Assert.Empty(owner.Store.ListGone());
            Assert.Empty(member.Store.ListGone());
        }
    }

    [Fact]
    public async Task Money_bills_and_recurring_invoices_put_back_with_undo_stay_on_both_pcs()
    {
        var (owner, member) = await TwoPcs();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var entry = owner.Store.SaveEntry(new Webignite.Core.Finance.MoneyEntry { Id = "e1", Kind = Webignite.Core.Finance.EntryKind.Expense, Date = today, Amount = 450 });
        var bill = owner.Store.SaveSupplierBill(new Webignite.Core.Finance.SupplierBill { Id = "b1", Supplier = "Karoo Print", Date = today, Total = 450, Category = "Other", Description = "Cards" });
        var retainer = owner.Store.SaveRetainer(new Webignite.Core.Retainers.Retainer { Id = "r1", ClientName = "Bosveld Builders", Title = "Hosting", Lines = [Samples.Priced("Hosting", 1, 450m)], Starts = today });
        await Sync(owner);
        await Sync(member);
        owner.Store.DeleteEntry(entry.Id);
        owner.Store.DeleteSupplierBill(bill.Id);
        owner.Store.DeleteRetainer(retainer.Id);
        await Sync(owner);
        await Sync(member);
        Assert.Null(member.Store.GetEntry(entry.Id));
        await Task.Delay(20, Cancel);
        owner.Store.SaveEntry(entry);
        owner.Store.SaveSupplierBill(bill);
        owner.Store.SaveRetainer(retainer);
        for (var round = 0; round < 3; round++)
        {
            await Sync(owner);
            await Sync(member);
        }
        foreach (var pc in new[] { owner, member })
        {
            Assert.NotNull(pc.Store.GetEntry(entry.Id));
            Assert.NotNull(pc.Store.GetSupplierBill(bill.Id));
            Assert.NotNull(pc.Store.GetRetainer(retainer.Id));
        }
        Assert.Equal(0, (await owner.Sync.SyncAsync(Cancel)).Sent);
        Assert.Equal(0, (await member.Sync.SyncAsync(Cancel)).Sent);
    }

    [Fact]
    public async Task A_quote_put_back_by_an_older_ignis_stops_going_back_and_forth()
    {
        var (owner, member) = await TwoPcs();
        var draft = owner.Store.Save(Quote("Bosveld Builders"));
        // As an Ignis from before left it: the quote is here, and so is the note that it was deleted.
        owner.Store.PutGone("document", draft.Id, draft.Updated.AddMinutes(-1));
        owner.Store.PutAsSynced(draft);
        for (var round = 0; round < 2; round++)
        {
            await Sync(owner);
            await Sync(member);
            Assert.NotNull(member.Store.Get(draft.Id));
        }
        Assert.Equal(0, (await owner.Sync.SyncAsync(Cancel)).Sent);
        Assert.NotNull(owner.Store.Get(draft.Id));
    }

    [Fact]
    public async Task A_chat_message_with_a_screenshot_reaches_the_other_pc_whole_and_counts_as_unread_there()
    {
        var (owner, member) = await TwoPcs();
        var eddie = new ChatService(owner.Store);
        var jaco = new ChatService(member.Store);
        var picture = Enumerable.Range(0, Webignite.Core.Chat.ChatRules.PartBytes + 5000).Select(i => (byte)(i % 199)).ToArray();
        var sent = eddie.Send("Here's the homepage", [("Screenshot.png", picture)])!;
        await Sync(owner);
        await Sync(member);

        var arrived = Assert.Single(jaco.Messages());
        Assert.Equal("Here's the homepage", arrived.Text);
        Assert.Equal(picture, jaco.FileBytes(arrived.Files[0]));
        Assert.Equal("You", eddie.NameOf(sent.From));
        Assert.Equal(1, jaco.Unread);
        Assert.Single(jaco.NewlyArrived());
        Assert.Empty(jaco.NewlyArrived()); // told once
        jaco.MarkRead();
        Assert.Equal(0, jaco.Unread);
        Assert.Equal(0, eddie.Unread); // his own message isn't unread for him
    }

    [Fact]
    public async Task A_pictures_data_arriving_counts_as_news_so_the_chat_is_drawn_again_with_the_picture()
    {
        var (owner, member) = await TwoPcs();
        var eddie = new ChatService(owner.Store);
        var picture = Enumerable.Range(0, Webignite.Core.Chat.ChatRules.PartBytes + 5000).Select(i => (byte)(i % 199)).ToArray();
        eddie.Send("", [("funny.jpg", picture)]);
        await Sync(owner);

        // The message and each of the picture's two parts are news: any of them may come in a sync of its own.
        var arrived = await member.Sync.SyncAsync(Cancel);
        Assert.True(arrived.Worked, arrived.Problem);
        Assert.Equal(3, arrived.Changed);
        Assert.Equal(0, (await member.Sync.SyncAsync(Cancel)).Changed); // and only once
    }

    [Fact]
    public async Task The_business_settings_reach_the_partner_and_a_change_there_comes_back_but_looks_stay_on_each_pc()
    {
        var (eddie, jaco) = await TwoPcs();
        eddie.Store.SetSetting("documents", new DocumentSettings { InvoiceDueDays = 14 });
        eddie.Store.SetSetting("price-list", new List<string> { "Hosting, 12 months" });
        eddie.Store.SetSetting("appearance", "dark");
        await Sync(eddie);
        await Sync(jaco);
        Assert.Equal(14, jaco.Store.GetSetting<DocumentSettings>("documents")!.InvoiceDueDays);
        Assert.Equal(["Hosting, 12 months"], jaco.Store.GetSetting<List<string>>("price-list")!);
        Assert.Null(jaco.Store.GetSetting<string>("appearance"));

        await Task.Delay(20, Cancel);
        jaco.Store.SetSetting("documents", jaco.Store.GetSetting<DocumentSettings>("documents")! with { QuoteExpiryDays = 60 });
        await Sync(jaco);
        await Sync(eddie);
        var back = eddie.Store.GetSetting<DocumentSettings>("documents")!;
        Assert.Equal((14, 60), (back.InvoiceDueDays, back.QuoteExpiryDays));

        // Nothing goes back and forth once both have the same.
        Assert.Equal(0, (await eddie.Sync.SyncAsync(Cancel)).Changed);
        Assert.Equal(0, (await jaco.Sync.SyncAsync(Cancel)).Changed);
    }

    [Fact]
    public async Task My_status_reaches_my_partner_with_each_sync()
    {
        var (eddie, jaco) = await TwoPcs();
        var eddieChat = new ChatService(eddie.Store);
        var jacoChat = new ChatService(jaco.Store);
        eddie.Sync.MyPresence = () => eddieChat.Mine();
        jaco.Sync.PresenceArrived = p => jacoChat.TakeIn(p);
        Assert.Equal(Webignite.Core.Chat.PresenceState.Offline, jacoChat.PartnerShown);

        eddieChat.Chosen = Webignite.Core.Chat.PresenceState.Busy;
        await Sync(eddie);
        await Sync(jaco);
        Assert.Equal(Webignite.Core.Chat.PresenceState.Busy, jacoChat.PartnerShown);

        eddieChat.Chosen = Webignite.Core.Chat.PresenceState.Available;
        await Sync(eddie);
        await Sync(jaco);
        Assert.Equal(Webignite.Core.Chat.PresenceState.Available, jacoChat.PartnerShown);
    }

    [Fact]
    public async Task The_name_each_person_gives_themselves_reaches_the_other_pc()
    {
        var (eddie, jaco) = await TwoPcs();
        // Eddie's PC still calls his partner "Partner"; Jaco's own name comes over with Jaco's next sync.
        Assert.Equal(ProjectRules.DefaultPartner, eddie.Store.GetSetting<TeamSettings>("team")!.Partner!.Name);
        await Sync(jaco);
        await Sync(eddie);
        var team = eddie.Store.GetSetting<TeamSettings>("team")!;
        Assert.Equal("Jaco", team.Partner!.Name);
        Assert.Equal("jaco@webignite.co.za", team.Partner.Email);

        // Jaco renames himself: Eddie's PC follows.
        var jacoTeam = jaco.Store.GetSetting<TeamSettings>("team")!;
        jaco.Store.SetSetting("team", jacoTeam with { Me = jacoTeam.Me! with { Name = "Jaco van Wyk" } });
        await Sync(jaco);
        await Sync(eddie);
        Assert.Equal("Jaco van Wyk", eddie.Store.GetSetting<TeamSettings>("team")!.Partner!.Name);
        Assert.Equal("Eddie", jaco.Store.GetSetting<TeamSettings>("team")!.Partner!.Name);
    }

    [Fact]
    public async Task A_feature_switched_off_on_one_pc_is_off_on_the_other_and_back_on_again()
    {
        var (eddie, jaco) = await TwoPcs();
        var features = Webignite.Core.Layout.FeatureCatalogue.SettingName;
        Webignite.Core.Layout.FeatureSettings On(Pc pc) => pc.Store.GetSetting<Webignite.Core.Layout.FeatureSettings>(features) ?? new();

        eddie.Store.SetSetting(features, On(eddie).With(Webignite.Core.Layout.Feature.Time, on: false));
        await Sync(eddie);
        await Sync(jaco);
        Assert.False(On(jaco).Has(Webignite.Core.Layout.Feature.Time));

        // Switched back on by the partner, later: the later change wins on both.
        await Task.Delay(20, Cancel);
        jaco.Store.SetSetting(features, On(jaco).With(Webignite.Core.Layout.Feature.Time, on: true));
        await Sync(jaco);
        await Sync(eddie);
        Assert.True(On(eddie).Has(Webignite.Core.Layout.Feature.Time));
        Assert.True(On(jaco).Has(Webignite.Core.Layout.Feature.Time));
    }
}
