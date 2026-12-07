using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Webignite.Core.Accounts;
using Webignite.Data;
using Webignite.Server;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>When each person last used Ignis: sent by everyone, seen only by the workspace's owner.</summary>
public sealed class TeamActivityTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-activity-").FullName;
    private readonly WebApplicationFactory<Program> server;
    private readonly LocalStore store;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public TeamActivityTests()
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

    private AccountClient Client()
    {
        var client = new AccountClient(store, new MemorySecretStore(), server.Server.CreateHandler());
        Assert.Null(client.UseServer("http://localhost"));
        return client;
    }

    [Fact]
    public async Task Only_the_owner_sees_when_each_person_last_used_Ignis()
    {
        using var owner = Client();
        Assert.True((await owner.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, Cancel)).Worked);
        var invite = (await owner.InviteAsync(Cancel)).Value!;
        using var member = Client();
        Assert.True((await member.SignUpAsync("jaco@webignite.co.za", "bosveld thunder storm", null, invite.Code, Cancel)).Worked);

        // Before anyone has sent a time, the owner sees the team with none.
        var before = (await owner.TeamActivityAsync(Cancel)).Value!;
        Assert.All(before.Members, m => Assert.Null(m.LastUsed));

        var used = DateTimeOffset.UtcNow.AddMinutes(-12);
        Assert.True((await member.SendActivityAsync(used, Cancel)).Worked);
        // Open but not used since Ignis started: connected, with no time of use.
        Assert.True((await owner.SendActivityAsync(null, Cancel)).Worked);

        var team = (await owner.TeamActivityAsync(Cancel)).Value!;
        var jaco = team.Members.Single(m => m.Email == "jaco@webignite.co.za");
        Assert.Equal(used.ToUnixTimeSeconds(), jaco.LastUsed!.Value.ToUnixTimeSeconds());
        Assert.NotNull(jaco.LastConnected);
        var eddie = team.Members.Single(m => m.Email == "eddie@webignite.co.za");
        Assert.Null(eddie.LastUsed);
        Assert.NotNull(eddie.LastConnected);

        // A member asking is refused, and learns nothing about anyone.
        var refused = await member.TeamActivityAsync(Cancel);
        Assert.Null(refused.Value);
        Assert.Equal(403, refused.Status);
    }
}
