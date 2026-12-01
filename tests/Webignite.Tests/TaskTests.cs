using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Webignite.Core.Tasks;
using Webignite.Data;

namespace Webignite.Tests;

public sealed class TaskTests : IDisposable
{
    private static readonly DateOnly Today = Samples.Today;
    private static readonly DateTimeOffset Now = new(2026, 10, 31, 8, 0, 0, TimeSpan.Zero);
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-").FullName;

    private static TaskItem Task(string title, DateOnly? due = null, bool done = false) =>
        new() { Id = TaskItem.NewId(), Title = title, Due = due, Done = done, Created = Now };

    private static StoredDocument Stored(Document doc, DocumentStatus status, DateTimeOffset when, string? number = null) =>
        new() { Id = StoredDocument.NewId(), Document = Samples.Completed(doc), Status = status, Created = when, Updated = when, Xero = new() { Number = number } };

    [Fact]
    public void Groups_by_due_date()
    {
        Assert.Equal(TaskGroup.Overdue, TaskGroups.Of(Task("a", Today.AddDays(-1)), Today));
        Assert.Equal(TaskGroup.Today, TaskGroups.Of(Task("a", Today), Today));
        Assert.Equal(TaskGroup.Upcoming, TaskGroups.Of(Task("a", Today.AddDays(3)), Today));
        Assert.Equal(TaskGroup.Someday, TaskGroups.Of(Task("a"), Today));
        Assert.Equal(TaskGroup.Done, TaskGroups.Of(Task("a", Today.AddDays(-9), done: true), Today));
    }

    [Fact]
    public void Sorts_soonest_first()
    {
        var sorted = TaskGroups.Sort([Task("later", Today.AddDays(5)), Task("none"), Task("soon", Today)]).Select(t => t.Title);
        Assert.Equal(["soon", "later", "none"], sorted);
    }

    [Fact]
    public void A_quote_is_followed_up_a_week_after_it_was_emailed_and_never_before()
    {
        var quote = Stored(Samples.NewInvoice() with { Kind = DocumentKind.Quote }, DocumentStatus.InXero, Now.AddDays(-10), "QU-0012");
        quote = quote with { Xero = quote.Xero with { Id = "q12" } };
        // In Xero but never emailed: the client hasn't seen it, so nothing to follow up.
        Assert.Empty(AutomaticTasks.Suggest([quote], new HashSet<string>(), new TaskSettings(), Today, Now));
        Assert.Empty(AutomaticTasks.Suggest([quote with { Delivery = quote.Delivery with { Emailed = Now.AddDays(-3) } }], new HashSet<string>(), new TaskSettings(), Today, Now));

        var task = Assert.Single(AutomaticTasks.Suggest([quote with { Delivery = quote.Delivery with { Emailed = Now.AddDays(-8) } }], new HashSet<string>(), new TaskSettings(), Today, Now));
        Assert.Equal("Follow up QU-0012 for Karoo Coffee Roasters", task.Title);
        Assert.Equal(Today, task.Due);
        Assert.Equal(TaskSource.Auto, task.Source);
    }

    [Fact]
    public void An_overdue_invoice_gets_one_to_do_per_reminder_round()
    {
        var doc = Samples.NewInvoice() with { Date = Today.AddDays(-20), DueOrExpiryDate = Today.AddDays(-13) };
        var invoice = Stored(doc, DocumentStatus.InXero, Now.AddDays(-20), "INV-0101").WithXero(x => x with { Id = "i101" });
        var task = Assert.Single(AutomaticTasks.Suggest([invoice], new HashSet<string>(), new TaskSettings(), Today, Now));
        Assert.Equal($"Chase overdue INV-0101 for Karoo Coffee Roasters, {Money.Show(450m)}", task.Title);

        // Reminder emailed yesterday: nothing new until a week has gone by, then the next round's to-do.
        var chased = invoice with { Delivery = invoice.Delivery with { Chased = Now.AddDays(-1), ChaseCount = 1 } };
        var known = new HashSet<string> { task.AutoKey! };
        Assert.Empty(AutomaticTasks.Suggest([chased], known, new TaskSettings(), Today, Now));
        var next = Assert.Single(AutomaticTasks.Suggest([chased with { Delivery = chased.Delivery with { Chased = Now.AddDays(-8) } }], known, new TaskSettings(), Today, Now));
        Assert.NotEqual(task.AutoKey, next.AutoKey);
        Assert.True(AutomaticTasks.IsChase(next));
    }

    [Fact]
    public void The_same_invoice_here_twice_gets_one_to_do()
    {
        var doc = Samples.NewInvoice() with { Date = Today.AddDays(-20), DueOrExpiryDate = Today.AddDays(-13) };
        var first = Stored(doc, DocumentStatus.InXero, Now.AddDays(-20), "INV-1055").WithXero(x => x with { Id = "a" });
        var second = first with { Id = "copy" };
        Assert.Single(AutomaticTasks.Suggest([first, second], new HashSet<string>(), new TaskSettings(), Today, Now));
    }

    [Fact]
    public void Invoice_not_yet_due_gets_nothing()
    {
        var invoice = Stored(Samples.NewInvoice(), DocumentStatus.InXero, Now, "INV-0102");
        Assert.Empty(AutomaticTasks.Suggest([invoice], new HashSet<string>(), new TaskSettings(), Today, Now));
    }

    [Fact]
    public void Old_draft_gets_a_reminder_but_a_new_one_does_not()
    {
        var old = Stored(Samples.NewInvoice(), DocumentStatus.Draft, Now.AddDays(-4));
        var fresh = Stored(Samples.NewInvoice(), DocumentStatus.Draft, Now);
        var task = Assert.Single(AutomaticTasks.Suggest([old, fresh], new HashSet<string>(), new TaskSettings(), Today, Now));
        Assert.Equal("Finish the draft invoice for Karoo Coffee Roasters", task.Title);
    }

    [Fact]
    public void Store_raises_each_reminder_once_even_after_it_is_deleted()
    {
        using var store = new LocalStore(Path.Combine(folder, "t.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        store.Save(Stored(Samples.NewInvoice(), DocumentStatus.Draft, Now.AddDays(-5)) with { });
        // Save resets Created to the real now, so look a week past the real today for the draft to count as old.
        var later = DateOnly.FromDateTime(DateTime.Today).AddDays(7);

        Assert.Equal(1, store.RaiseAutomaticTasks(new TaskSettings(), later));
        Assert.Equal(0, store.RaiseAutomaticTasks(new TaskSettings(), later));

        store.DeleteTask(Assert.Single(store.ListTasks()).Id);
        Assert.Empty(store.ListTasks());
        Assert.Equal(0, store.RaiseAutomaticTasks(new TaskSettings(), later));
    }

    [Fact]
    public void Store_saves_ticks_and_deletes_tasks()
    {
        using var store = new LocalStore(Path.Combine(folder, "t.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        var task = store.SaveTask(Task("Call Karoo about the logo", Today));
        store.SaveTask(task with { Done = true, DoneAt = Now });

        Assert.True(Assert.Single(store.ListTasks()).Done);
        store.DeleteTask(task.Id);
        Assert.Empty(store.ListTasks());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }
}

public sealed class NextWeekTests
{
    [Theory]
    [InlineData("2026-11-08", "2026-11-09")] // Sunday: tomorrow
    [InlineData("2026-11-09", "2026-11-16")] // Monday: a week on
    [InlineData("2026-11-04", "2026-11-09")] // Wednesday
    [InlineData("2026-11-07", "2026-11-09")] // Saturday
    public void Next_week_is_the_coming_monday(string today, string expected) =>
        Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            Webignite.Core.Tasks.TaskGroups.NextMonday(DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture)));
}
