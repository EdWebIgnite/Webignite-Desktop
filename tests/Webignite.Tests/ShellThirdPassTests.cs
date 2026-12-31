using System.Security.Cryptography;
using Webignite.Core.Assistants;
using Webignite.Core.Calendar;
using Webignite.Core.Documents;
using Webignite.Core.Layout;
using Webignite.Core.Mail;
using Webignite.Core.Overview;
using Webignite.Core.Projects;
using Webignite.Core.Search;
using Webignite.Data;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>The rules behind the third pass over the shell in docs/bug-review.md; each test names its finding.</summary>
public sealed class ShellThirdPassTests
{
    private static readonly DateOnly Today = new(2026, 11, 16);
    private static readonly DateTimeOffset Now = new(2026, 11, 16, 8, 0, 0, TimeSpan.Zero);

    private static StoredDocument Invoice(string id, decimal total, string? currency = null, string customer = "Karoo Coffee", string? xero = "x", DateTimeOffset? made = null, DocumentStatus status = DocumentStatus.InXero) => new()
    {
        Id = id, Status = status, Created = made ?? Now, Xero = xero is null ? new XeroLink() : new XeroLink { Id = xero + id, Number = "INV-" + id, Status = "AUTHORISED" },
        Document = new Document
        {
            Kind = DocumentKind.Invoice, Origin = DocumentOrigin.New, Customer = new Customer { Name = customer }, Currency = currency, Date = Today, DueOrExpiryDate = Today.AddDays(20),
            Lines = [new Line { Description = "Hosting", Quantity = 1, UnitPrice = total }], Total = total,
        },
    };

    [Fact] // X92
    public void Search_finds_projects_and_their_tasks()
    {
        var sources = new SearchSources
        {
            Projects = [new Project { Id = "p", Name = "Karoo website" }, Everyday.Make()],
            ProjectTasks = [new ProjectTask { Id = "t", ProjectId = "p", Title = "Resize the banner" }, new ProjectTask { Id = "d", ProjectId = "p", Title = "Old banner", Done = true }],
        };
        Assert.Equal(["t"], QuickSearch.Find("banner", sources).Select(h => h.ProjectTask!.Id));
        Assert.Equal([HitKind.Project, HitKind.ProjectTask], QuickSearch.Find("karoo", sources).Select(h => h.Kind));
        Assert.Equal("Karoo website", QuickSearch.Find("banner", sources)[0].Detail);
        Assert.DoesNotContain(QuickSearch.Find(Everyday.Name, sources), h => h.Kind == HitKind.Project);
    }

    [Fact] // X100
    public void Two_mails_with_one_subject_are_two_hits()
    {
        MailSummary Mail(uint uid) => new() { AccountId = "a", Folder = "INBOX", Uid = uid, Subject = "Invoice", Date = Now };
        var hits = QuickSearch.Find("invoice", new SearchSources { Mail = [Mail(1), Mail(2)] });
        Assert.False(hits[0].IsSame(hits[1]));
        Assert.True(hits[1].IsSame(QuickSearch.Find("invoice", new SearchSources { Mail = [Mail(2)] })[0]));
    }

    private sealed class Pretoria : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("sa", TimeSpan.FromHours(2), "sa", "sa");
    }

    [Fact] // X93
    public void Assistants_get_times_by_this_pcs_clock()
    {
        Assert.Equal("2026-11-16 10:00", new Pretoria().When(Now));
        Assert.Equal("2026-11-17 01:30", new Pretoria().When(new DateTimeOffset(2026, 11, 16, 18, 30, 0, TimeSpan.FromHours(-5))));
        Assert.Equal("10:00", new Pretoria().TimeOf(Now));
    }

    [Fact] // X94
    public void Approvals_dismissed_show_again_when_another_comes_in()
    {
        var first = Invoice("1", 100m, xero: null, status: DocumentStatus.AwaitingApproval);
        SummaryLine? Line(IReadOnlyDictionary<string, DateOnly> dismissed, params StoredDocument[] documents) =>
            MorningSummary.Build(new SummaryInput { Today = Today, Documents = documents, Dismissed = dismissed }).FirstOrDefault(l => l.Target == SummaryTarget.Approvals);
        var none = new Dictionary<string, DateOnly>();
        var dismissed = MorningSummary.Dismiss(none, Line(none, first)!, Today);
        Assert.Null(Line(dismissed, first));
        Assert.NotNull(Line(dismissed, Invoice("2", 200m, xero: null, made: Now.AddDays(1), status: DocumentStatus.AwaitingApproval)));
    }

    [Fact] // X95
    public void The_menu_keeps_currencies_apart()
    {
        var figures = MenuFigures.For([Invoice("1", 1000.40m), Invoice("2", 500m, "USD")], Today);
        Assert.Equal($"{Money.Show(1000m)[..^3]} + {Money.Show(500m, "USD")[..^3]} owed", figures["Invoices"].Text);
        Assert.Equal($"{Money.Show(500m, "USD")[..^3]} owed", MenuFigures.For([Invoice("2", 500m, "USD")], Today)["Invoices"].Text);
    }

    [Fact] // X96
    public void An_invoice_in_xero_shows_its_number_on_overview() => Assert.Equal("INV-1, Karoo Coffee", BusinessCards.DocumentTitle(Invoice("1", 100m)));

    [Theory] // X97
    [InlineData("Staff training", EventKind.Meeting)]
    [InlineData("Trainee interview", EventKind.Meeting)]
    [InlineData("Constraints review", EventKind.Meeting)]
    [InlineData("Butterfly garden quote", EventKind.Meeting)]
    [InlineData("Long term plan", EventKind.Meeting)]
    [InlineData("Callum's birthday", EventKind.Meeting)]
    [InlineData("Fly to Cape Town", EventKind.Travel)]
    [InlineData("Flights booked", EventKind.Travel)]
    [InlineData("Check-in opens", EventKind.Travel)]
    [InlineData("Half term", EventKind.School)]
    [InlineData("Term 2 starts", EventKind.School)]
    [InlineData("Parents’ evening", EventKind.School)]
    [InlineData("Preschool concert", EventKind.School)]
    [InlineData("Teams catch-up", EventKind.Call)]
    public void An_entrys_kind_goes_by_whole_words(string title, EventKind kind) =>
        Assert.Equal(kind, EventKinds.Guess(new CalendarEvent { Id = "e", Title = title, Date = Today }));

    [Fact] // X98
    public void What_is_owed_in_xero_is_known_when_xero_cant_be_asked()
    {
        StoredDocument[] documents = [Invoice("1", 1000m), Invoice("2", 200m), Invoice("3", 50m, customer: "Someone else"), Invoice("4", 70m, xero: null)];
        Assert.Equal($"{Money.Show(1200m)} on 2 invoices in Xero", Statements.OwedInXero(["Karoo Coffee"], documents));
        Assert.Null(Statements.OwedInXero(["Nobody"], documents));
    }

    [Fact] // X99
    public void A_reminder_stands_only_while_the_time_is_the_same()
    {
        var at = Today.ToDateTime(new TimeOnly(14, 0));
        var reminder = new Reminder("k", ReminderKind.Event, "e", "Board", at, at.AddMinutes(-10), "");
        var meeting = new CalendarEvent { Id = "e", Title = "Board", Date = Today, Start = new TimeOnly(14, 0) };
        Assert.True(Reminders.StillFor(reminder, meeting));
        Assert.False(Reminders.StillFor(reminder, meeting with { Start = new TimeOnly(15, 0) }));
        Assert.False(Reminders.StillFor(reminder, (CalendarEvent?)null));
        Assert.True(Reminders.StillFor(reminder, false, Today, new TimeOnly(14, 0)));
        Assert.False(Reminders.StillFor(reminder, false, Today.AddDays(1), new TimeOnly(14, 0)));
        Assert.False(Reminders.StillFor(reminder, true, Today, new TimeOnly(14, 0)));
    }

    [Fact] // X101
    public void A_late_meeting_an_assistant_moves_stops_at_midnight()
    {
        var folder = Directory.CreateTempSubdirectory("webignite-shell3-").FullName;
        try
        {
            using var store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
            store.SaveEvent(new CalendarEvent { Id = "m", Title = "Launch", Date = Today, Start = new(18, 0), End = new(20, 0) });
            new AssistantPa(store, new Pretoria()).ProposeMove("m", "2026-11-17", "23:00", null, null);
            var kept = Assert.Single(store.GetSetting<List<Webignite.Core.Assistants.AssistantProposal>>("assistant-proposals")!);
            Assert.Equal((new TimeOnly(23, 0), new TimeOnly(23, 59)), (kept.NewStart, kept.NewEnd));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(folder, true);
        }
    }
}
