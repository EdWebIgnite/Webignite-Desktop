using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Webignite.Core.Chat;
using Webignite.Core.Projects;
using Webignite.Core.Sync;
using Webignite.Data;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>
/// The space on the sync server and clearing old files, through the real server running in memory: only the owner
/// sees or clears, only parts of files can go, and every PC takes the same files off.
/// </summary>
public sealed class FileClearingTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-clearing-").FullName;
    private readonly WebApplicationFactory<Program> server;
    private readonly ManualClock clock = new(new DateTimeOffset(2025, 11, 2, 8, 0, 0, TimeSpan.Zero));
    private readonly List<IDisposable> made = [];

    public FileClearingTests()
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

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed record Pc(LocalStore Store, AccountClient Account, ProjectService Projects, SyncService Sync, FileClearer Clearing, string ChatFiles);

    private Pc NewPc(string name, string myName)
    {
        var store = new LocalStore(Path.Combine(folder, name + ".db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        made.Add(store);
        store.SetSetting("team", ProjectRules.Ensure(new TeamSettings(), myName));
        var account = new AccountClient(store, new MemorySecretStore(), server.Server.CreateHandler());
        made.Add(account);
        Assert.Null(account.UseServer("http://localhost"));
        var projects = new ProjectService(store, () => store.GetSetting<TeamSettings>("team")!.Me!.Id, clock, Path.Combine(folder, name + "-files"));
        var sync = new SyncService(store, account, clock) { AttachmentsFolder = projects.AttachmentsFolder };
        made.Add(sync);
        var chatFiles = Path.Combine(folder, name + "-chat-files");
        return new Pc(store, account, projects, sync, new FileClearer(store, () => account, projects.AttachmentsFolder, chatFiles, clock), chatFiles);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private async Task<(Pc Owner, Pc Member)> TwoPcs()
    {
        var owner = NewPc("eddie", "Eddie");
        Assert.True((await owner.Account.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, Cancel)).Worked);
        var invite = await owner.Account.InviteAsync(Cancel);
        var member = NewPc("lize", "Lize");
        var joined = await member.Account.SignUpAsync("lize@webignite.co.za", "fynbos table mountain", null, invite.Value!.Code, Cancel);
        Assert.True(joined.Worked, joined.Problem);
        return (owner, member);
    }

    private static async Task Sync(Pc pc)
    {
        var result = await pc.Sync.SyncAsync(Cancel);
        Assert.True(result.Worked, result.Problem);
    }

    private ChatFile SendFile(Pc pc, string name, int size)
    {
        var (file, parts) = ChatRules.Split(name, RandomNumberGenerator.GetBytes(size));
        pc.Store.SaveChatMessage(new ChatMessage { Id = ChatMessage.NewId(), From = "eddie", Text = name, Files = [file], Sent = clock.Now });
        foreach (var part in parts)
            pc.Store.SaveChatPart(part);
        return file;
    }

    private static long Bytes(ServerSpace space, string kind) => space.Kinds.FirstOrDefault(k => k.Kind == kind)?.Bytes ?? 0;

    [Fact]
    public async Task Files_older_than_the_age_picked_go_from_the_server_and_both_pcs_and_newer_ones_stay()
    {
        var (owner, member) = await TwoPcs();
        var project = owner.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Kloof Street Dental site", Shared = true }).Saved!;
        var task = owner.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Send the wireframes" }).Saved!;
        var source = Path.Combine(folder, "Wireframes.pdf");
        File.WriteAllBytes(source, RandomNumberGenerator.GetBytes(AttachmentParts.PartBytes + 500));
        var oldAttachment = owner.Projects.Attach(task.Id, source).Saved!.Attachments.Single();
        var oldFile = SendFile(owner, "Logo.png", ChatRules.PartBytes * 2 + 10);
        clock.Now = clock.Now.AddMonths(10);
        var newFile = SendFile(owner, "Quote.pdf", 2000);
        await Sync(owner);
        await Sync(member);
        Assert.NotNull(member.Store.ListChatParts(oldFile.Id).FirstOrDefault());
        Assert.True(File.Exists(member.Projects.PathOf(task.Id, oldAttachment)));

        var before = (await owner.Account.ServerSpaceAsync(Cancel)).Value!;
        Assert.True(Bytes(before, SyncKinds.ChatPart) > 0);
        Assert.True(Bytes(before, SyncKinds.AttachPart) > 0);
        Assert.True(before.DatabaseBytes > 0);

        // Older than 6 months: the logo and the wireframes, not last week's quote.
        Assert.Equal(2, owner.Clearing.Count(FileClearingRules.Before(clock.Now, 6)).Files);
        var (worked, text) = await owner.Clearing.ClearAsync(6, "eddie", Cancel);
        Assert.True(worked, text);
        Assert.StartsWith("Cleared 2 files", text);

        var after = (await owner.Account.ServerSpaceAsync(Cancel)).Value!;
        Assert.Equal(0, Bytes(after, SyncKinds.AttachPart));
        Assert.True(Bytes(after, SyncKinds.ChatPart) is > 0 and < 10_000); // only the quote's part, not the logo's 300 KB
        Assert.Empty(owner.Store.ListChatParts(oldFile.Id));
        Assert.NotEmpty(owner.Store.ListChatParts(newFile.Id));
        Assert.False(File.Exists(owner.Projects.PathOf(task.Id, oldAttachment)));

        // The date reaches the partner's PC with the next sync, and it takes the same files off.
        await Sync(owner);
        await Sync(member);
        Assert.NotNull(member.Clearing.Current);
        Assert.True(member.Clearing.ApplyHere());
        Assert.False(member.Clearing.ApplyHere()); // done once
        Assert.Empty(member.Store.ListChatParts(oldFile.Id));
        Assert.NotEmpty(member.Store.ListChatParts(newFile.Id));
        Assert.False(File.Exists(member.Projects.PathOf(task.Id, oldAttachment)));

        // The messages and the task stay, with the file marked cleared.
        var message = member.Store.ListChatMessages().Single(m => m.Files.Any(f => f.Id == oldFile.Id));
        Assert.True(FileClearingRules.IsCleared(message.Sent, member.Clearing.Current));
        Assert.Single(member.Store.GetProjectTask(task.Id)!.Attachments);
    }

    [Fact]
    public async Task Only_the_owner_sees_the_space_or_clears_and_only_parts_of_files_can_go()
    {
        var (owner, member) = await TwoPcs();
        Assert.Equal(403, (await member.Account.ServerSpaceAsync(Cancel)).Status);
        Assert.Equal(403, (await member.Account.ClearPartsAsync(new ClearRequest([new ClearedPart(SyncKinds.ChatPart, "abc-0")]), Cancel)).Status);
        Assert.Equal(403, (await member.Account.CompactServerAsync(Cancel)).Status);

        // An invoice is never cleared, whoever asks.
        var refused = await owner.Account.ClearPartsAsync(new ClearRequest([new ClearedPart(SyncKinds.Document, "inv-1")]), Cancel);
        Assert.Equal(400, refused.Status);
        Assert.True((await owner.Account.CompactServerAsync(Cancel)).Worked);
    }
}
