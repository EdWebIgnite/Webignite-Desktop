using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Webignite.Core.Documents;
using Webignite.Data;
using Webignite.Server;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>Quote, invoice and credit note numbers from the sync server, so the PCs in a workspace count in one list.</summary>
public sealed class SharedNumberTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-numbers-").FullName;
    private readonly WebApplicationFactory<Program> server;
    private readonly LocalStore store;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public SharedNumberTests()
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
        store = new LocalStore(Path.Combine(folder, "app.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
    }

    public void Dispose()
    {
        store.Dispose();
        server.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private AccountClient Client(HttpMessageHandler? handler = null)
    {
        var client = new AccountClient(store, new MemorySecretStore(), handler ?? server.Server.CreateHandler());
        Assert.Null(client.UseServer("http://localhost"));
        return client;
    }

    private NumberGiver Giver(AccountClient client) => new(store, () => client, () => client.IsSignedIn);

    private async Task<(AccountClient Eddie, AccountClient Partner)> Workspace()
    {
        var eddie = Client();
        Assert.True((await eddie.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, Cancel)).Worked);
        var invite = (await eddie.InviteAsync(Cancel)).Value!;
        var partner = Client();
        Assert.True((await partner.SignUpAsync("partner@webignite.co.za", "bosveld thunder storm", null, invite.Code, Cancel)).Worked);
        return (eddie, partner);
    }

    [Fact]
    public async Task Two_pcs_never_get_the_same_number_and_asking_again_gets_the_same_one()
    {
        var (eddie, partner) = await Workspace();
        using var _ = eddie;
        using var __ = partner;
        var here = Giver(eddie);
        var there = Giver(partner);
        Assert.True(here.Shared);

        // Both PCs think INV-0042 is next: the second to ask gets INV-0043.
        var first = await here.AskAsync(SharedNumbers.Invoices, null, "INV-0042", "doc-a", Cancel);
        var second = await there.AskAsync(SharedNumbers.Invoices, null, "INV-0042", "doc-b", Cancel);
        Assert.Equal(new GivenNumber("INV-0042", NumberSource.Server), first);
        Assert.Equal("INV-0043", second.Number);

        // An answer lost on the way: asking again for the same invoice gets the same number, none is used up.
        Assert.Equal("INV-0042", (await here.AskAsync(SharedNumbers.Invoices, null, "INV-0042", "doc-a", Cancel)).Number);

        // A start set in Settings jumps ahead; a PC that is behind never takes a number back.
        Assert.Equal("INV-0100", (await there.AskAsync(SharedNumbers.Invoices, null, "INV-0100", "doc-c", Cancel)).Number);
        Assert.Equal("INV-0101", (await here.AskAsync(SharedNumbers.Invoices, null, "INV-0044", "doc-d", Cancel)).Number);

        // Quotes, another prefix and another company each count on their own.
        Assert.Equal("QU-0007", (await here.AskAsync(SharedNumbers.Quotes, null, "QU-0007", "doc-e", Cancel)).Number);
        Assert.Equal("WEB-001", (await here.AskAsync(SharedNumbers.Invoices, null, "WEB-001", "doc-f", Cancel)).Number);
        Assert.Equal("INV-0001", (await there.AskAsync(SharedNumbers.Invoices, "northfield", "INV-0001", "doc-g", Cancel)).Number);
        Assert.Equal("CN-0003", (await there.AskAsync(SharedNumbers.CreditNotes, null, "CN-0003", "doc-a-credit-1", Cancel)).Number);
    }

    [Fact]
    public async Task Not_signed_in_the_pc_numbers_on_its_own()
    {
        using var client = Client();
        var given = await Giver(client).AskAsync(SharedNumbers.Invoices, null, "INV-0042", "doc-a", Cancel);
        Assert.Equal(new GivenNumber(null, NumberSource.Here), given);
        Assert.True(given.NumberHere);
    }

    [Fact]
    public async Task A_server_from_before_numbers_leaves_the_pc_numbering_on_its_own_and_says_to_update_it()
    {
        var old = new Answering(server.Server.CreateHandler(), _ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var client = Client(old);
        Assert.True((await client.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, Cancel)).Worked);
        var giver = Giver(client);

        old.Answer = true;
        var given = await giver.AskAsync(SharedNumbers.Invoices, null, "INV-0042", "doc-a", Cancel);
        Assert.Equal(NumberSource.ServerTooOld, given.From);
        Assert.True(given.NumberHere);
        Assert.True(giver.ServerTooOld);

        // Updated, it gives numbers and the note goes.
        old.Answer = false;
        Assert.Equal("INV-0042", (await giver.AskAsync(SharedNumbers.Invoices, null, "INV-0042", "doc-a", Cancel)).Number);
        Assert.False(giver.ServerTooOld);
    }

    [Fact]
    public async Task With_no_signal_nothing_is_numbered()
    {
        var offline = new Answering(server.Server.CreateHandler(), _ => throw new HttpRequestException("No route to host"));
        using var client = Client(offline);
        Assert.True((await client.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, Cancel)).Worked);

        offline.Answer = true;
        var given = await Giver(client).AskAsync(SharedNumbers.Invoices, null, "INV-0042", "doc-a", Cancel);
        Assert.Equal(new GivenNumber(null, NumberSource.NoSignal, NumberGiver.NoSignal), given);
        Assert.False(given.NumberHere);
    }

    [Fact]
    public void Two_asking_at_once_get_different_numbers()
    {
        var kept = new ServerStore(Path.Combine(folder, "numbers.db"));
        var numbers = new long[40];
        Parallel.For(0, numbers.Length, i => numbers[i] = kept.GiveNumber("workspace", "list", $"doc-{i}", 1));
        Assert.Equal(Enumerable.Range(1, numbers.Length).Select(i => (long)i), numbers.Order());
        Assert.Equal(numbers[5], kept.GiveNumber("workspace", "list", "doc-5", 1));
        Assert.Equal(1, kept.GiveNumber("another workspace", "list", "doc-0", 1));
    }

    // Answers the numbers address itself while Answer is set, as an older server or no signal would; all else goes to the server.
    private sealed class Answering(HttpMessageHandler server, Func<HttpRequestMessage, HttpResponseMessage> answer) : DelegatingHandler(server)
    {
        public bool Answer { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Answer && request.RequestUri!.AbsolutePath.EndsWith("/api/numbers/next", StringComparison.Ordinal)
                ? Task.FromResult(answer(request))
                : base.SendAsync(request, cancellationToken);
    }
}
