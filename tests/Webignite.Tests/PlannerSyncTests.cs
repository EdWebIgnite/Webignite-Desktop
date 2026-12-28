using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Webignite.Core.Projects;
using Webignite.Core.Sync;
using Webignite.Data;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>Shared projects going between two PCs through the real sync server, running in memory.</summary>
public sealed class PlannerSyncTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-sync-").FullName;
    private readonly WebApplicationFactory<Program> server;
    private readonly ManualClock clock = new(new DateTimeOffset(2026, 11, 2, 8, 0, 0, TimeSpan.Zero));
    private readonly List<IDisposable> made = [];

    public PlannerSyncTests()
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

    /// <summary>One PC: its own database, vault, sign-in, projects and sync.</summary>
    private sealed record Pc(LocalStore Store, AccountClient Account, ProjectService Projects, SyncService Sync)
    {
        public Teammate Me => Store.GetSetting<TeamSettings>("team")!.Me!;
    }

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
        return new Pc(store, account, projects, sync);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>Eddie makes the workspace on his PC; his partner joins with an invite on hers.</summary>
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

    private static async Task<SyncResult> Sync(Pc pc)
    {
        var result = await pc.Sync.SyncAsync(Cancel);
        Assert.True(result.Worked, result.Problem);
        return result;
    }

    private static Project Shared(Pc pc, string name, bool shared = true) =>
        pc.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = name, Shared = shared }).Saved!;

    private static ProjectTask Task(Pc pc, Project project, string title) =>
        pc.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = title }).Saved!;

    [Fact] // P14 in the bug review
    public async Task A_project_its_maker_shared_and_the_other_stops_sharing_stays_with_both_and_can_be_shared_again()
    {
        var (owner, member) = await TwoPcs();
        var project = Shared(owner, "Kloof Street Dental site");
        var task = Task(owner, project, "Send the wireframes");
        await Sync(owner);
        await Sync(member);

        clock.Now = clock.Now.AddMinutes(1);
        member.Projects.Change(project.Id, p => p with { Shared = false });
        await Sync(member);
        await Sync(owner);
        await Sync(member);
        // Each has a copy of their own from then on.
        Assert.False(member.Projects.Get(project.Id)!.Shared);
        Assert.False(owner.Projects.Get(project.Id)!.Shared);
        Task(member, project, "Only here");
        await Sync(member);
        await Sync(owner);
        Assert.Single(owner.Projects.AllTasks(project.Id));

        clock.Now = clock.Now.AddMinutes(1);
        member.Projects.Change(project.Id, p => p with { Shared = true });
        await Sync(member);
        await Sync(owner);
        await Sync(member);
        Assert.True(owner.Projects.Get(project.Id)!.Shared);
        Assert.Equal("Send the wireframes", member.Projects.GetTask(task.Id)!.Title);
        Assert.Equal(2, owner.Projects.AllTasks(project.Id).Count);
    }

    [Fact] // P63 in the bug review
    public async Task A_task_moved_to_a_project_that_is_no_longer_shared_goes_from_the_other_pc()
    {
        var (owner, member) = await TwoPcs();
        var (site, own) = (Shared(owner, "Kloof Street Dental site"), Shared(owner, "My own admin"));
        var task = Task(owner, site, "Send the wireframes");
        await Sync(owner);
        await Sync(member);
        clock.Now = clock.Now.AddMinutes(1);
        owner.Projects.Change(own.Id, p => p with { Shared = false });
        await Sync(owner);
        await Sync(member);
        Assert.Contains(member.Projects.AllTasks(site.Id), t => t.Id == task.Id);

        clock.Now = clock.Now.AddMinutes(1);
        Assert.NotNull(owner.Projects.MoveTask(task.Id, own.Id).Saved);
        await Sync(owner);
        await Sync(member);

        Assert.Empty(member.Projects.AllTasks(site.Id));
        Assert.Empty(member.Projects.AllTasks(own.Id));
        Assert.Equal(own.Id, owner.Projects.GetTask(task.Id)!.ProjectId);
        Assert.Null(owner.Projects.GetTask(task.Id)!.Deleted);
    }

    [Fact] // P64 in the bug review
    public async Task What_an_older_build_could_not_read_is_read_after_an_update()
    {
        var (owner, member) = await TwoPcs();
        await Sync(owner);
        await Sync(member);
        var task = Task(owner, Shared(owner, "Kloof Street Dental site"), "Send the wireframes");
        await Sync(owner);
        await Sync(owner);
        // As this build left it: read past, not understood.
        member.Store.SetSetting("sync", member.Sync.State with { Cursor = owner.Sync.State.Cursor, LeftUnreadBy = member.Sync.Build });
        await Sync(member);
        Assert.Null(member.Projects.GetTask(task.Id));

        member.Store.SetSetting("sync", member.Sync.State with { LeftUnreadBy = "the build before" });
        await Sync(member);
        Assert.Equal("Send the wireframes", member.Projects.GetTask(task.Id)!.Title);
        Assert.Null(member.Sync.State.LeftUnreadBy);
    }

    [Fact]
    public async Task A_shared_project_made_on_one_pc_shows_on_the_other_and_personal_ones_stay()
    {
        var (owner, member) = await TwoPcs();
        var project = Shared(owner, "Kloof Street Dental site");
        var task = Task(owner, project, "Send the wireframes");
        owner.Projects.AddComment(task.Id, "Client wants it by Friday");
        var personal = Shared(owner, "My own admin", shared: false);
        Task(owner, personal, "Renew licence disc");

        var sent = await Sync(owner);
        Assert.True(sent.Sent >= 4); // the team, the project, the task, the comment, the activity
        await Sync(member);

        Assert.Equal("Kloof Street Dental site", member.Store.GetProject(project.Id)!.Name);
        Assert.Equal("Send the wireframes", member.Store.GetProjectTask(task.Id)!.Title);
        Assert.Single(member.Store.ListComments(task.Id));
        Assert.NotEmpty(member.Store.ListActivity(task.Id));
        Assert.Null(member.Store.GetProject(personal.Id));
        Assert.DoesNotContain(member.Store.ListProjectTasks(), t => t.ProjectId == personal.Id);

        // Nothing changed: nothing goes again.
        Assert.Equal(0, (await Sync(owner)).Sent);
    }

    [Fact]
    public async Task A_sticker_added_or_removed_on_one_PC_reaches_the_other()
    {
        var (owner, member) = await TwoPcs();
        await Sync(owner);
        await Sync(member);
        var at = DateTimeOffset.UtcNow;
        owner.Store.SaveSticker(new Webignite.Core.Chat.Sticker { Id = "sticker-1", Name = "Thumbs up", Picture = [1, 2, 3], Added = at, Updated = at });
        var quick = await owner.Sync.SyncAsync(quick: true, Cancel);
        Assert.True(quick.Worked, quick.Problem);
        await member.Sync.SyncAsync(quick: true, Cancel);
        Assert.Equal([1, 2, 3], member.Store.GetSticker("sticker-1")!.Picture);

        member.Store.SaveSticker(Webignite.Core.Chat.StickerRules.Remove(member.Store.GetSticker("sticker-1")!, at.AddMinutes(1)));
        await Sync(member);
        await Sync(owner);
        Assert.True(owner.Store.GetSticker("sticker-1")!.Removed);
        Assert.Empty(Webignite.Core.Chat.StickerRules.Kept(owner.Store.ListStickers()));
        Assert.Equal(0, (await Sync(owner)).Sent);
    }

    [Fact]
    public async Task A_quick_sync_sends_chat_at_once_and_leaves_project_changes_for_the_next_full_one()
    {
        var (owner, member) = await TwoPcs();
        var project = Shared(owner, "Kloof Street Dental site");
        await Sync(owner);
        await Sync(member);

        var task = Task(owner, project, "Send the wireframes");
        owner.Store.SaveChatMessage(new Webignite.Core.Chat.ChatMessage { Id = "chat-1", From = "eddie", Text = "Wireframes coming", Sent = DateTimeOffset.UtcNow });
        var quick = await owner.Sync.SyncAsync(quick: true, Cancel);
        Assert.True(quick.Worked, quick.Problem);
        Assert.Equal(1, quick.Sent);
        await member.Sync.SyncAsync(quick: true, Cancel);
        Assert.NotNull(member.Store.GetChatMessage("chat-1"));
        Assert.Null(member.Store.GetProjectTask(task.Id));
        // The project already sent stays as it is on the other PC: a quick sync takes nothing back.
        Assert.True(member.Store.GetProject(project.Id)!.Shared);

        await Sync(owner);
        await member.Sync.SyncAsync(quick: true, Cancel);
        Assert.Equal("Send the wireframes", member.Store.GetProjectTask(task.Id)!.Title);
    }

    [Fact]
    public async Task A_file_attached_on_one_pc_arrives_on_the_other()
    {
        var (owner, member) = await TwoPcs();
        var project = Shared(owner, "Kloof Street Dental site");
        var task = Task(owner, project, "Send the wireframes");
        // Bigger than one part, so it travels in pieces and is put back together.
        var bytes = new byte[AttachmentParts.PartBytes * 2 + 1234];
        new Random(7).NextBytes(bytes);
        var source = Path.Combine(folder, "Wireframes.pdf");
        File.WriteAllBytes(source, bytes);
        var attached = owner.Projects.Attach(task.Id, source).Saved!.Attachments.Single();

        await Sync(owner);
        await Sync(member);

        var arrived = member.Store.GetProjectTask(task.Id)!.Attachments.Single();
        var path = member.Projects.PathOf(task.Id, arrived);
        Assert.True(File.Exists(path));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(attached.Id, arrived.Id);

        // Nothing goes again, from either PC.
        Assert.Equal(0, (await Sync(owner)).Sent);
        Assert.Equal(0, (await Sync(member)).Sent);
    }

    [Fact]
    public void Parts_that_make_no_sense_are_turned_away_before_anything_is_written()
    {
        var good = AttachmentParts.Split("task1", new TaskAttachment("att1", "a.pdf", 10, DateTimeOffset.UtcNow, "eddie"), new byte[10]).Single();
        Assert.True(AttachmentParts.IsSound(good));
        Assert.False(AttachmentParts.IsSound(good with { TaskId = "../../Windows" }));
        Assert.False(AttachmentParts.IsSound(good with { Index = 3 }));
        Assert.False(AttachmentParts.IsSound(good with { Bytes = AttachmentParts.MostBytes + 1 }));
        Assert.False(AttachmentParts.IsSound(good with { Data = new byte[11] }));
    }

    [Fact]
    public void Everything_goes_on_the_first_sync_and_then_every_fifteen_minutes()
    {
        var start = new DateTimeOffset(2026, 11, 11, 9, 0, 0, TimeSpan.Zero);
        Assert.True(Webignite.Core.Sync.SyncTiming.FullDue(null, start));
        Assert.False(Webignite.Core.Sync.SyncTiming.FullDue(start, start.AddMinutes(14)));
        Assert.True(Webignite.Core.Sync.SyncTiming.FullDue(start, start.AddMinutes(15)));
    }

    [Fact]
    public async Task Messages_on_a_shared_project_reach_the_other_pc_with_their_replies()
    {
        var (owner, member) = await TwoPcs();
        var project = Shared(owner, "Kloof Street Dental site");
        var kickOff = owner.Projects.PostMessage(project.Id, "Kick-off", "Here's the plan").Saved!;
        await Sync(owner);
        await Sync(member);
        Assert.Equal("Kick-off", Assert.Single(member.Projects.Messages(project.Id)).Start.Subject);

        clock.Now = clock.Now.AddMinutes(1);
        member.Projects.PostMessage(project.Id, "", "Looks good", kickOff.Id);
        await Sync(member);
        await Sync(owner);
        Assert.Equal("Looks good", Assert.Single(owner.Projects.Messages(project.Id)[0].Replies).Text);
    }

    [Fact]
    public async Task Different_fields_changed_on_each_pc_are_both_kept_and_the_same_field_goes_to_the_later_change()
    {
        var (owner, member) = await TwoPcs();
        var project = Shared(owner, "Retainer: Bokaap Bakery");
        var task = Task(owner, project, "Monthly SEO report");
        await Sync(owner);
        await Sync(member);

        clock.Now = clock.Now.AddMinutes(5);
        owner.Projects.ChangeTask(task.Id, t => t with { Title = "Monthly SEO report (October)", Notes = "Eddie's notes" });
        clock.Now = clock.Now.AddMinutes(5);
        member.Projects.ChangeTask(task.Id, t => t with { Due = new DateOnly(2026, 11, 14), Notes = "Lize's notes" });

        await Sync(owner);
        await Sync(member);
        await Sync(owner);

        foreach (var pc in new[] { owner, member })
        {
            var merged = pc.Store.GetProjectTask(task.Id)!;
            Assert.Equal("Monthly SEO report (October)", merged.Title);
            Assert.Equal(new DateOnly(2026, 11, 14), merged.Due);
            Assert.Equal("Lize's notes", merged.Notes); // both changed it; hers was later
        }
        // Settled: neither PC has anything left to send.
        Assert.Equal(0, (await Sync(member)).Sent);
        Assert.Equal(0, (await Sync(owner)).Sent);
    }

    [Fact]
    public async Task A_deletion_reaches_the_other_pc()
    {
        var (owner, member) = await TwoPcs();
        var project = Shared(owner, "Old campaign");
        var task = Task(owner, project, "Archive the ads");
        await Sync(owner);
        await Sync(member);

        clock.Now = clock.Now.AddMinutes(1);
        Assert.NotNull(member.Projects.Delete(project.Id));
        await Sync(member);
        await Sync(owner);

        Assert.Null(owner.Projects.Get(project.Id));
        Assert.Null(owner.Projects.GetTask(task.Id));
    }

    [Fact]
    public async Task A_task_moved_to_a_personal_project_or_a_project_no_longer_shared_goes_from_the_other_pc()
    {
        var (owner, member) = await TwoPcs();
        var project = Shared(owner, "Kloof Street Dental site");
        var task = Task(owner, project, "Private note to self");
        var other = Shared(owner, "Bokaap Bakery");
        var kept = Task(owner, other, "Stays with the project");
        var personal = Shared(owner, "My own admin", shared: false);
        await Sync(owner);
        await Sync(member);
        Assert.NotNull(member.Projects.GetTask(task.Id));

        clock.Now = clock.Now.AddMinutes(1);
        owner.Projects.MoveTask(task.Id, personal.Id);
        owner.Projects.Change(other.Id, p => p with { Shared = false });
        await Sync(owner);
        await Sync(member);

        Assert.Null(member.Projects.GetTask(task.Id));
        Assert.Null(member.Projects.Get(other.Id));
        Assert.Equal(0, (await Sync(member)).Sent); // nothing of them goes back
        Assert.Null(member.Store.GetProject(personal.Id));
        // On Eddie's PC nothing changed, and nothing more goes.
        Assert.Equal("Private note to self", owner.Projects.GetTask(task.Id)!.Title);
        Assert.NotNull(owner.Projects.Get(other.Id));
        Assert.Equal(0, (await Sync(owner)).Sent);

        // Shared again: it comes back on the other PC.
        clock.Now = clock.Now.AddMinutes(1);
        owner.Projects.Change(other.Id, p => p with { Shared = true });
        await Sync(owner);
        await Sync(member);
        Assert.NotNull(member.Projects.GetTask(kept.Id));

        // And a task moved back into a shared project comes back too.
        clock.Now = clock.Now.AddMinutes(1);
        owner.Projects.MoveTask(task.Id, project.Id);
        await Sync(owner);
        await Sync(member);
        Assert.Equal("Private note to self", member.Projects.GetTask(task.Id)!.Title);
    }

    [Fact]
    public async Task A_task_moved_into_a_shared_project_brings_its_comments_and_history()
    {
        var (owner, member) = await TwoPcs();
        var personal = Shared(owner, "My own admin", shared: false);
        var project = Shared(owner, "Kloof Street Dental site");
        var task = Task(owner, personal, "Draft the welcome mail");
        owner.Projects.AddComment(task.Id, "Use the new logo.");
        await Sync(owner);
        await Sync(member);

        clock.Now = clock.Now.AddMinutes(1);
        owner.Projects.MoveTask(task.Id, project.Id);
        await Sync(owner);
        await Sync(member);

        Assert.Equal("Draft the welcome mail", member.Projects.GetTask(task.Id)!.Title);
        Assert.Equal("Use the new logo.", Assert.Single(member.Projects.Comments(task.Id)).Text);
        Assert.NotEmpty(member.Projects.Activity(task.Id));
    }

    [Fact]
    public async Task Tasks_given_to_someone_stay_given_to_the_right_person_on_the_partners_pc()
    {
        var (owner, member) = await TwoPcs();
        var lizeBefore = member.Me.Id;
        var partnerOnEddiesPc = owner.Store.GetSetting<TeamSettings>("team")!.Partner!.Id;

        // Lize shares a project of her own before Eddie's PC has ever synced: hers waits for his ids.
        var hers = Shared(member, "Lize's launch checklist");
        var herTask = member.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = hers.Id, Title = "Book the photographer", AssignedTo = lizeBefore }).Saved!;
        var waiting = await Sync(member);
        Assert.True(waiting.WaitingForOwner);
        Assert.Equal(0, waiting.Sent);

        var project = Shared(owner, "Kloof Street Dental site");
        var forLize = owner.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Write the copy", AssignedTo = partnerOnEddiesPc }).Saved!;
        await Sync(owner);
        await Sync(member);

        // Lize's PC now uses Eddie's ids for both of them, and her own records were changed over.
        var team = member.Store.GetSetting<TeamSettings>("team")!;
        Assert.Equal(partnerOnEddiesPc, team.Me!.Id);
        Assert.Equal("Lize", team.Me.Name);
        Assert.Equal("Eddie", team.Partner!.Name);
        Assert.Equal(team.Me.Id, member.Store.GetProjectTask(forLize.Id)!.AssignedTo);
        Assert.Equal(team.Me.Id, member.Store.GetProjectTask(herTask.Id)!.AssignedTo);
        Assert.Equal(team.Me.Id, member.Store.GetProjectTask(herTask.Id)!.Created.By);
        Assert.Contains(member.Projects.Mine(team.Me.Id), t => t.Id == forLize.Id);

        // And her project reaches Eddie, given to the person he calls his partner.
        await Sync(member);
        await Sync(owner);
        Assert.Equal(partnerOnEddiesPc, owner.Store.GetProjectTask(herTask.Id)!.AssignedTo);
    }

    [Fact]
    public async Task A_second_pc_of_the_owners_takes_on_the_ids_the_first_one_sent()
    {
        var (owner, _) = await TwoPcs();
        var project = Shared(owner, "Kloof Street Dental site");
        await Sync(owner);

        var laptop = NewPc("laptop", "Eddie");
        Assert.True((await laptop.Account.SignInAsync("eddie@webignite.co.za", "karoo rooibos sunrise", cancel: Cancel)).Worked);
        await Sync(laptop);
        Assert.Equal(owner.Me.Id, laptop.Me.Id);

        var made = Task(laptop, laptop.Store.GetProject(project.Id)!, "Written on the laptop");
        await Sync(laptop);
        await Sync(owner);
        Assert.Equal(owner.Me.Id, owner.Store.GetProjectTask(made.Id)!.Created.By);
    }

    [Fact]
    public async Task A_record_the_server_changed_or_swapped_is_not_taken_in()
    {
        var (owner, member) = await TwoPcs();
        var project = Shared(owner, "Real project");
        await Sync(owner);

        // Someone with the server's database swaps one record's locked content for another's.
        var key = RecordLock.KeyFrom(owner.Account.WorkspaceKey!);
        var json = JsonSerializer.Serialize(new Project { Id = "other", Name = "Planted" }, RecordLock.Json);
        var lockedForAnother = RecordLock.Seal(SyncKinds.Project, "other", json, key);
        Assert.Null(RecordLock.Open(SyncKinds.Project, project.Id, lockedForAnother, key));
        Assert.True((await owner.Account.PushAsync([new SyncRecord(SyncKinds.Project, project.Id, lockedForAnother)], Cancel)).Worked);
        Assert.True((await owner.Account.PushAsync([new SyncRecord(SyncKinds.Task, "junk", "bm90IGxvY2tlZA==")], Cancel)).Worked);

        var result = await Sync(member);
        Assert.Equal(2, result.Unreadable);
        Assert.Null(member.Store.GetProject(project.Id));
        Assert.Null(member.Store.GetProject("other"));
    }

    [Fact]
    public async Task The_server_keeps_records_to_its_workspace_and_refuses_odd_ones()
    {
        var (owner, _) = await TwoPcs();
        var stranger = NewPc("stranger", "Stranger");
        Assert.True((await stranger.Account.SignUpAsync("someone@example.com", "another long password", "Elsewhere", null, Cancel)).Worked);

        Assert.True((await owner.Account.PushAsync([new SyncRecord(SyncKinds.Project, "p1", "bG9ja2Vk")], Cancel)).Worked);
        var theirs = await stranger.Account.PullAsync(0, Cancel);
        Assert.Empty(theirs.Value!.Records);

        // A kind from a newer app goes through; one that isn't small letters doesn't.
        Assert.True((await owner.Account.PushAsync([new SyncRecord("somethingnew", "p1", "bG9ja2Vk")], Cancel)).Worked);
        Assert.False((await owner.Account.PushAsync([new SyncRecord("../invoice", "p1", "bG9ja2Vk")], Cancel)).Worked);
        Assert.False((await owner.Account.PushAsync([new SyncRecord(SyncKinds.Project, "../p1", "bG9ja2Vk")], Cancel)).Worked);
        Assert.False((await owner.Account.PushAsync([new SyncRecord(SyncKinds.Project, "p2", "")], Cancel)).Worked);
        var tooMany = Enumerable.Range(0, SyncLimits.RecordsPerPush + 1).Select(i => new SyncRecord(SyncKinds.Task, $"t{i}", "bG9ja2Vk")).ToList();
        Assert.False((await owner.Account.PushAsync(tooMany, Cancel)).Worked);
    }

    [Fact]
    public async Task Pulling_comes_in_pages_and_picks_up_where_it_left_off()
    {
        var (owner, member) = await TwoPcs();
        var batch = Enumerable.Range(0, SyncLimits.RecordsPerPull + 20).Select(i => new SyncRecord(SyncKinds.Task, $"t{i}", "bG9ja2Vk")).ToList();
        Assert.True((await owner.Account.PushAsync(batch[..SyncLimits.RecordsPerPush], Cancel)).Worked);
        Assert.True((await owner.Account.PushAsync(batch[SyncLimits.RecordsPerPush..], Cancel)).Worked);

        var first = (await member.Account.PullAsync(0, Cancel)).Value!;
        Assert.True(first.More);
        Assert.Equal(SyncLimits.RecordsPerPull, first.Records.Count);
        var second = (await member.Account.PullAsync(first.Cursor, Cancel)).Value!;
        Assert.False(second.More);
        Assert.Equal(20, second.Records.Count);

        // A record sent again moves to the end, so a PC that already had it gets the new copy.
        Assert.True((await owner.Account.PushAsync([batch[0] with { Payload = "bmV3ZXI=" }], Cancel)).Worked);
        var third = (await member.Account.PullAsync(second.Cursor, Cancel)).Value!;
        Assert.Equal("bmV3ZXI=", Assert.Single(third.Records).Payload);
    }

    [Fact]
    public async Task People_added_to_a_project_on_both_pcs_at_once_are_both_kept_and_a_removal_follows()
    {
        var (owner, member) = await TwoPcs();
        var project = Shared(owner, "Strategy review");
        await Sync(owner);
        await Sync(member);

        // Each adds someone different before either has synced.
        clock.Now = clock.Now.AddMinutes(1);
        owner.Projects.Change(project.Id, p => ProjectPeople.Add(p, "contact-thandi", "Decision maker", getsUpdates: true));
        clock.Now = clock.Now.AddMinutes(1);
        member.Projects.Change(project.Id, p => ProjectPeople.Add(p, "contact-pieter", "Finance", getsUpdates: false));
        await Sync(owner);
        await Sync(member);
        await Sync(owner);

        string[] Who(Pc pc) => [.. pc.Store.GetProject(project.Id)!.People.Select(p => p.ContactId!).Order()];
        Assert.Equal(["contact-pieter", "contact-thandi"], Who(owner));
        Assert.Equal(["contact-pieter", "contact-thandi"], Who(member));

        // One takes Pieter off while the other changes Thandi's role: both changes are kept.
        clock.Now = clock.Now.AddMinutes(1);
        var pieter = owner.Store.GetProject(project.Id)!.People.Single(p => p.ContactId == "contact-pieter");
        owner.Projects.Change(project.Id, p => ProjectPeople.Remove(p, pieter.Id));
        clock.Now = clock.Now.AddMinutes(1);
        var thandi = member.Store.GetProject(project.Id)!.People.Single(p => p.ContactId == "contact-thandi");
        member.Projects.Change(project.Id, p => ProjectPeople.WithRole(p, thandi.Id, "Sponsor"));
        await Sync(owner);
        await Sync(member);
        await Sync(owner);

        foreach (var pc in new[] { owner, member })
        {
            var person = Assert.Single(pc.Store.GetProject(project.Id)!.People);
            Assert.Equal(("contact-thandi", "Sponsor"), (person.ContactId, person.Role));
        }
    }
}
