using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Webignite.Data;
using Webignite.Phone.ViewModels;
using Webignite.Services;

namespace Webignite.Phone.Tests;

/// <summary>Signing the phone in from the PC's QR code, against the real sync server running in memory.</summary>
public sealed class PhoneSignInTests : IAsyncDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ignis-phone-sync-").FullName;
    private readonly WebApplicationFactory<Program> server;
    private readonly LocalStore pcStore;
    private readonly AccountClient pc;
    private readonly StandInPhone phone = new();
    private readonly PhoneShell shell;

    public PhoneSignInTests()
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
        pcStore = new LocalStore(Path.Combine(folder, "pc.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        pc = new AccountClient(pcStore, new MemorySecretStore(), server.Server.CreateHandler());
        Assert.Null(pc.UseServer("http://localhost"));
        shell = new PhoneShell(new PhoneServices(phone, syncHandler: server.Server.CreateHandler()) { FetchReleases = _ => Task.FromResult("[]") });
    }

    public async ValueTask DisposeAsync()
    {
        await shell.Services.DisposeAsync();
        pc.Dispose();
        pcStore.Dispose();
        await server.DisposeAsync();
        phone.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task The_phone_signs_in_from_the_pc_code_from_settings_and_signs_out_after_a_yes()
    {
        var token = TestContext.Current.CancellationToken;
        Assert.True((await pc.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, token)).Worked);
        var made = (await pc.PairPhoneAsync(token)).Value!;

        shell.Start();
        var settings = new SettingsViewModel(shell);
        shell.Go(settings);
        Assert.False(settings.IsSignedIn);
        settings.SignInFromPcCommand.Execute(null);
        var scan = Assert.IsType<ScanSignInViewModel>(shell.Current);

        phone.NextScan = "https://example.com";
        await scan.ScanCommand.ExecuteAsync(null);
        Assert.False(scan.HasScanned);
        Assert.Contains("isn't a sign-in", scan.Message, StringComparison.Ordinal);

        // The PC's server address is "http://localhost", as the in-memory server answers there.
        phone.NextScan = made.Payload;
        await scan.ScanCommand.ExecuteAsync(null);
        Assert.True(scan.HasScanned);
        scan.Code = "ABCD-EFGH";
        await scan.SignInCommand.ExecuteAsync(null);
        Assert.Contains("doesn't fit", scan.Message, StringComparison.Ordinal);

        scan.Code = made.Code;
        await scan.SignInCommand.ExecuteAsync(null);
        Assert.True(shell.Services.Account.IsSignedIn);
        Assert.Equal(pc.WorkspaceKey, shell.Services.Account.WorkspaceKey);
        Assert.Same(settings, shell.Current);
        Assert.Equal("Signed in as eddie@webignite.co.za. Your mailboxes, clients, quotes and invoices are on their way.", shell.Note?.Text);
        Assert.True(settings.IsSignedIn);
        Assert.Equal("Signed in as eddie@webignite.co.za.", settings.SignedInAs);

        settings.SignOutCommand.Execute(null);
        Assert.True(settings.AskingToSignOut);
        Assert.True(shell.Services.Account.IsSignedIn);
        await settings.ConfirmSignOutCommand.ExecuteAsync(null);
        Assert.False(settings.IsSignedIn);
        Assert.False(shell.Services.Account.HasWorkspaceKey);
    }
}
