using Webignite.Core.Chat;
using Webignite.Core.Projects;
using Webignite.Core.Sync;

namespace Webignite.Tests;

/// <summary>Which files a clear takes, and how the space on the sync server is put in words.</summary>
public sealed class FileClearingRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.FromHours(2));

    private static ChatMessage Message(DateTimeOffset sent, params ChatFile[] files) =>
        new() { Id = ChatMessage.NewId(), From = "eddie", Files = files, Sent = sent };

    [Fact]
    public void Only_files_sent_or_attached_before_the_date_are_taken_and_each_of_their_parts()
    {
        var before = FileClearingRules.Before(Now, 6);
        var messages = new[] { Message(Now.AddMonths(-7), new ChatFile("old", "Logo.png", 300_000, 2)), Message(Now.AddMonths(-1), new ChatFile("new", "Quote.pdf", 2000, 1)) };
        var task = new ProjectTask
        {
            Id = "t1", ProjectId = "p1", Title = "Wireframes",
            Attachments = [new TaskAttachment("a-old", "Old.pdf", 10, Now.AddYears(-1), "eddie"), new TaskAttachment("a-new", "New.pdf", 10, Now, "eddie"),
                new TaskAttachment("a-big", "Video.mp4", AttachmentParts.MostBytes + 1, Now.AddYears(-1), "eddie")],
        };

        Assert.Equal(["old-0", "old-1"], FileClearingRules.ChatParts(messages, before).Select(p => p.Id));
        Assert.Equal([new ClearedPart(SyncKinds.AttachPart, "a-old-0")], FileClearingRules.TaskParts([task], before));
        Assert.Equal((2, 300_010L), FileClearingRules.Count(messages, [task], before));
    }

    [Fact]
    public void A_clear_never_brings_back_what_an_earlier_one_took()
    {
        var earlier = new FileClearing(Now.AddMonths(-3), Now, "eddie");
        var older = new FileClearing(Now.AddMonths(-12), Now, "eddie");

        Assert.Same(earlier, FileClearingRules.Later(earlier, older));
        Assert.Same(earlier, FileClearingRules.Later(older, earlier));
        Assert.Same(older, FileClearingRules.Later(null, older));
        Assert.True(FileClearingRules.IsCleared(Now.AddMonths(-4), earlier));
        Assert.False(FileClearingRules.IsCleared(Now.AddMonths(-2), earlier));
        Assert.False(FileClearingRules.IsCleared(Now.AddYears(-5), null));
    }

    [Fact]
    public void Only_parts_of_files_a_few_hundred_at_a_time_may_be_cleared()
    {
        Assert.True(ServerSpaceRules.IsFine(new ClearRequest([new ClearedPart(SyncKinds.ChatPart, "f1-0"), new ClearedPart(SyncKinds.AttachPart, "a1-0")])));
        Assert.False(ServerSpaceRules.IsFine(new ClearRequest([new ClearedPart(SyncKinds.Document, "inv-1")])));
        Assert.False(ServerSpaceRules.IsFine(new ClearRequest([new ClearedPart(SyncKinds.Chat, "m1")])));
        Assert.False(ServerSpaceRules.IsFine(new ClearRequest([new ClearedPart(SyncKinds.ChatPart, "../x")])));
        Assert.False(ServerSpaceRules.IsFine(new ClearRequest([])));
        Assert.False(ServerSpaceRules.IsFine(new ClearRequest([.. Enumerable.Range(0, ServerSpaceRules.MostPerClear + 1).Select(i => new ClearedPart(SyncKinds.ChatPart, $"f-{i}"))])));
    }

    [Fact]
    public void The_space_is_said_biggest_first_with_backups_apart()
    {
        var space = new ServerSpace([new KindSpace(SyncKinds.ChatPart, 40, 50L * 1024 * 1024), new KindSpace(SyncKinds.Document, 300, 2L * 1024 * 1024),
            new KindSpace(SyncKinds.Setting, 10, 1024), new KindSpace(SyncKinds.Chat, 900, 3L * 1024 * 1024)], 60L * 1024 * 1024, 30L * 1024 * 1024);

        var lines = ServerSpaceRules.Lines(space);

        Assert.StartsWith("Files sent in chat: ", lines[0]);
        Assert.StartsWith("Chat messages: ", lines[1]);
        Assert.StartsWith("Quotes, invoices, clients and the books: ", lines[2]);
        Assert.StartsWith("Everything else: ", lines[3]);
        Assert.Equal(4, lines.Count); // no task files, so no line for them
        Assert.Contains("in nightly backups", ServerSpaceRules.Summary(space));
        Assert.DoesNotContain("backups", ServerSpaceRules.Summary(space with { BackupsBytes = 0 }));
    }

    [Theory]
    [InlineData(0, "There are no files that old.")]
    [InlineData(1, "This takes 1 file")]
    [InlineData(3, "This takes 3 files")]
    public void What_a_clear_would_take_is_said_first(int files, string says) =>
        Assert.StartsWith(says, FileClearingRules.Preview(files, 1024));
}
