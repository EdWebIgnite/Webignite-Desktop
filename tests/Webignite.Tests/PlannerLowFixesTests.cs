using System.Net;
using System.Security.Cryptography;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Core.Projects;
using Webignite.Core.Renewals;
using Webignite.Core.Tools;
using Webignite.Data;
using Webignite.Services;
using Webignite.Services.Google;

namespace Webignite.Tests;

/// <summary>The Low findings for Planner in the bug review: the rules, and what the stores keep.</summary>
public sealed class PlannerLowFixesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-planner-low-").FullName;
    private readonly LocalStore store;
    private readonly ManualClock clock = new(new DateTimeOffset(2026, 11, 2, 8, 0, 0, TimeSpan.Zero));
    private readonly ProjectService projects;

    public PlannerLowFixesTests()
    {
        store = new LocalStore(Path.Combine(folder, "planner.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        store.SetSetting("team", ProjectRules.Ensure(new TeamSettings(), "Eddie"));
        projects = new ProjectService(store, () => Me, clock, Path.Combine(folder, "files"));
    }

    public void Dispose()
    {
        store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private string Me => store.GetSetting<TeamSettings>("team")!.Me!.Id;

    private Project Project(string name) => projects.Add(new Project { Id = ProjectRules.NewId(), Name = name }).Saved!;

    private ProjectTask Task(Project project, string title, Func<ProjectTask, ProjectTask>? with = null)
    {
        var task = new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = title };
        var (saved, problems) = projects.AddTask(with?.Invoke(task) ?? task);
        Assert.True(saved is not null, string.Join(" ", problems));
        return saved;
    }

    private static CalendarEvent AllDay(string title, DateOnly day) => new() { Id = CalendarEvent.NewId(), Title = title, Date = day };

    // P6

    [Fact]
    public void Undoing_a_move_puts_the_task_back_under_its_heading_with_what_waited_on_it()
    {
        var from = Project("Website");
        var to = Project("Shop");
        var heading = projects.AddHeading(from.Id, "Design").Saved!;
        var first = Task(from, "Brief", t => t with { HeadingId = heading.Id });
        var moved = Task(from, "Wireframes", t => t with { HeadingId = heading.Id });
        var sub = Task(from, "Mobile", t => t with { ParentId = moved.Id });
        var after = Task(from, "Build", t => t with { HeadingId = heading.Id });
        Assert.Empty(projects.AddDependency(moved.Id, first.Id).Problems);
        Assert.Empty(projects.AddDependency(after.Id, moved.Id).Problems);
        var order = projects.GetTask(moved.Id)!.Order;

        var place = projects.PlaceOf(moved.Id)!;
        Assert.NotNull(projects.MoveTask(moved.Id, to.Id).Saved);
        Assert.Equal([moved.Id], projects.GetTask(after.Id)!.BlockedBy);

        Assert.NotNull(projects.MoveBack(place).Saved);
        var back = projects.GetTask(moved.Id)!;
        Assert.Equal((from.Id, heading.Id, order), (back.ProjectId, back.HeadingId, back.Order));
        Assert.Equal([first.Id], back.BlockedBy);
        Assert.Equal([moved.Id], projects.GetTask(after.Id)!.BlockedBy);
        Assert.Equal((from.Id, moved.Id), (projects.GetTask(sub.Id)!.ProjectId, projects.GetTask(sub.Id)!.ParentId));
    }

    [Fact]
    public void Undoing_a_subtasks_move_makes_it_a_subtask_again_unless_its_task_has_gone()
    {
        var from = Project("Website");
        var to = Project("Shop");
        var main = Task(from, "Wireframes");
        var sub = Task(from, "Mobile", t => t with { ParentId = main.Id });

        var place = projects.PlaceOf(sub.Id)!;
        projects.MoveTask(sub.Id, to.Id);
        projects.MoveBack(place);
        Assert.Equal(main.Id, projects.GetTask(sub.Id)!.ParentId);

        projects.MoveTask(sub.Id, to.Id);
        projects.DeleteTask(main.Id);
        projects.MoveBack(place);
        Assert.Equal((from.Id, null), (projects.GetTask(sub.Id)!.ProjectId, projects.GetTask(sub.Id)!.ParentId));
    }

    // P7

    [Fact]
    public void South_African_holidays_with_easter_and_a_sunday_kept_on_the_monday()
    {
        static string? On(int y, int m, int d) => PublicHolidays.On(new DateOnly(y, m, d), "Africa/Johannesburg");
        Assert.Equal(new DateOnly(2027, 3, 28), PublicHolidays.Easter(2027));
        Assert.Equal(new DateOnly(2024, 3, 31), PublicHolidays.Easter(2024));
        Assert.Equal("Good Friday", On(2027, 3, 26));
        Assert.Equal("Family Day", On(2027, 3, 29));
        Assert.Equal("Human Rights Day (kept on the Monday)", On(2027, 3, 22));
        Assert.Equal("Day of Reconciliation", On(2026, 12, 16));
        Assert.Null(On(2026, 12, 28)); // the 26th on a Saturday isn't moved
        Assert.Equal("Day of Goodwill", On(2022, 12, 26));
        Assert.Null(PublicHolidays.On(new DateOnly(2026, 12, 16), "Europe/London"));
        Assert.Equal("Boxing Day", PublicHolidays.On(new DateOnly(2026, 12, 28), "Europe/London"));
        Assert.Null(PublicHolidays.On(new DateOnly(2026, 12, 25), "America/New_York"));
    }

    [Fact]
    public void Find_a_time_leaves_out_holidays_and_says_so_but_not_days_with_a_birthday_or_a_renewal()
    {
        var monday = new DateOnly(2026, 12, 14);
        var ask = new FindTimeAsk { From = monday, To = monday.AddDays(4), HolidaysOf = "Africa/Johannesburg", Count = 5, Minutes = 60 };
        var renewal = new Renewal { Id = "r", Name = "Office insurance", RenewsOn = monday.AddDays(1), Kind = RenewalKind.HomeInsurance };
        // A renewal put in the diary before entries could be marked as taking no time.
        var events = new[] { AllDay("Thandi's birthday", monday), RenewalRules.ToEvent(renewal, null, null) with { Free = false }, AllDay("Away in Knysna", monday.AddDays(3)) };

        var days = FindTime.Find(ask, events).Select(o => o.Day.Day).Distinct();
        Assert.Equal([14, 15, 18], days);
        Assert.Equal([(16, "Day of Reconciliation"), (17, "Away in Knysna")], FindTime.Skipped(ask, events).Select(s => (s.Day.Day, s.Why)));
        Assert.True(RenewalRules.ToEvent(renewal, null, null).Free);
    }

    // P8

    [Fact]
    public void A_reply_naming_a_time_is_read_against_the_times_as_mailed()
    {
        var day = new DateOnly(2026, 11, 5);
        var offer = new FindTimeOffer
        {
            Id = "o", Subject = "Site plan", ToAddress = "sam@site.co.uk", Made = clock.Now,
            Options = [new(day, new(10, 0), new(11, 0)), new(day, new(12, 0), new(13, 0))],
        };
        var reply = new MailSummary
        {
            AccountId = "a", Folder = "INBOX", Uid = 1, From = new MailPerson("Sam", "sam@site.co.uk"), Subject = "Re: Site plan", Date = clock.Now.AddHours(1), Preview = "Thursday at 10 works",
        };
        var asMailed = FindTime.InZone(offer.Options, TimeZones.Find("Africa/Johannesburg")!, TimeZones.Find("Europe/London")!);

        Assert.Equal(new TimeOnly(10, 0), asMailed[1].Start);
        Assert.Equal(1, FindTime.Answer(offer, [reply], asMailed)!.Picked);
    }

    // P10

    [Fact]
    public void Inbox_looks_back_90_days_at_most_and_marks_of_what_still_shows_are_kept()
    {
        var now = clock.Now;
        Assert.Equal(now - InboxRules.LongestLook, InboxRules.From(new InboxState { Since = now.AddYears(-2) }, now));
        Assert.Equal(now.AddDays(-3), InboxRules.From(new InboxState { Since = now.AddDays(-3) }, now));

        var state = InboxRules.MarkRead(new InboxState(), Enumerable.Range(0, 3000).Select(n => "k" + n));
        state = InboxRules.MarkRead(state, ["new1", "new2"], new HashSet<string> { "k0" });
        Assert.Contains("k0", state.Read);
        Assert.DoesNotContain("k1", state.Read);
        Assert.Contains("new2", state.Read);
    }

    // P12

    [Fact]
    public void A_time_the_clocks_skip_is_read_an_hour_later_instead_of_failing()
    {
        var london = TimeZones.Find("Europe/London")!;
        var here = TimeZones.Find("Africa/Johannesburg")!;
        var skipped = new DateTime(2027, 3, 28, 1, 30, 0);
        Assert.True(london.IsInvalidTime(skipped));
        Assert.Equal(new DateTime(2027, 3, 28, 3, 30, 0), TimeZones.Shift(skipped, london, here));
    }

    // P13

    [Theory]
    [InlineData(HttpStatusCode.Gone)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Taking_out_an_event_already_gone_from_google_is_done(HttpStatusCode answer)
    {
        using var http = new HttpClient(new Google(answer));
        var tokens = new Webignite.Xero.Auth.MemoryTokenStore();
        tokens.WriteRefreshToken("refresh");
        using var session = new GoogleCalendarSession("id", "secret", http, tokens);
        Assert.Empty(await session.DeleteEventAsync("me", "e1", TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<GoogleCalendarException>(() => session.PatchEventAsync("me", "e1", [], TestContext.Current.CancellationToken));
    }

    private sealed class Google(HttpStatusCode answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => System.Threading.Tasks.Task.FromResult(
            request.RequestUri!.Host.StartsWith("oauth2", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"t","expires_in":3600}""", System.Text.Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(answer));
    }

    // P18

    [Fact]
    public void A_new_due_date_moves_the_weekday_a_monthly_repeat_goes_by_wherever_it_was_changed()
    {
        var project = Project("Retainers");
        var second = new DateOnly(2026, 11, 10); // the second Tuesday
        var task = Task(project, "Report", t => t with { Due = second, DueTime = new(9, 0), Repeat = TaskRepeat.Monthly, RepeatOn = ProjectRules.WeekdayOf(second) });

        var moved = projects.ChangeTask(task.Id, t => t with { Due = new DateOnly(2026, 11, 19) }).Saved!; // the third Thursday
        Assert.Equal(ProjectRules.WeekdayOf(new DateOnly(2026, 11, 19)), moved.RepeatOn);
        Assert.Equal(new TimeOnly(9, 0), moved.DueTime);

        var undated = projects.ChangeTask(task.Id, t => t with { Due = null, Repeat = TaskRepeat.None }).Saved!;
        Assert.Null(undated.RepeatOn);
        Assert.Null(undated.DueTime);
    }

    // P21

    [Fact]
    public void Only_my_own_assistants_comments_are_mine()
    {
        var project = Project("Website");
        var task = Task(project, "Brief");
        var assistant = new ProjectService(store, () => Actors.Claude, clock, Path.Combine(folder, "files"));
        var comment = assistant.AddComment(task.Id, "Drafted the brief").Saved!;
        var message = assistant.PostMessage(project.Id, "Plan", "Here it is").Saved!;

        Assert.Equal((Me, Me), (comment.AskedBy, message.AskedBy));
        Assert.Null(projects.AddComment(task.Id, "Thanks").Saved!.AskedBy);
        Assert.True(Actors.IsMine(Actors.Claude, Me, Me));
        Assert.False(Actors.IsMine(Actors.Claude, "partner", Me));
        Assert.True(Actors.IsMine(Actors.ChatGpt, null, Me));
        Assert.False(Actors.IsMine("partner", null, Me));
    }

    // P22

    [Fact]
    public void A_task_added_under_a_filter_takes_its_person_and_company()
    {
        var task = new ProjectTask { Id = "t", ProjectId = "p", Title = "Call" };
        var added = ProjectRules.Filtered(task, null, null, "sam", "northfield");
        Assert.Equal(("sam", "northfield"), (added.For, added.CompanyId));
        added = ProjectRules.Filtered(task, null, null, Webignite.Core.People.WhoFor.Nobody, Webignite.Core.People.WhoFor.Nobody);
        Assert.Equal((null, null), (added.For, added.CompanyId));
    }

    // P24

    [Fact]
    public void A_deleted_tasks_files_go_after_30_days_and_others_stay()
    {
        var project = Project("Website");
        var (gone, kept, away) = (Task(project, "Gone"), Task(project, "Kept"), Task(project, "Away"));
        var file = Path.Combine(folder, "brief.txt");
        File.WriteAllText(file, "brief");
        string Attach(ProjectTask task)
        {
            var saved = projects.Attach(task.Id, file).Saved!;
            return projects.PathOf(task.Id, saved.Attachments[0]);
        }
        var (goneFile, keptFile, awayFile) = (Attach(gone), Attach(kept), Attach(away));
        clock.Now = clock.Now.AddMinutes(5);
        projects.DeleteTask(gone.Id);
        // As a sync leaves one the partner moved into a project of their own: its move and its deletion are one stamp.
        var stamp = new Stamp("partner", clock.Now);
        store.SaveProjectTask(projects.GetTask(away.Id)! with { Deleted = stamp, Fields = new Dictionary<string, Stamp> { ["project"] = stamp } });

        clock.Now = clock.Now.AddDays(29);
        Assert.Equal(0, projects.ClearDeletedFiles());
        clock.Now = clock.Now.AddDays(2);
        Assert.Equal(1, projects.ClearDeletedFiles());
        Assert.Equal((false, true, true), (File.Exists(goneFile), File.Exists(keptFile), File.Exists(awayFile)));
        Assert.Equal(0, projects.ClearDeletedFiles());
    }

    // P25

    [Fact]
    public void A_to_do_keeps_its_time_and_says_what_it_could_not_keep()
    {
        var team = store.GetSetting<TeamSettings>("team")!;
        var typed = new TypedTask { Title = "Call Sam", DueTime = new(15, 0), Tags = ["site"], Priority = TaskPriority.High, AssignedTo = team.Partner!.Id };
        Assert.Equal("Call Sam #site", TaskTyping.TitleWithoutProject(typed));
        Assert.Contains($"isn't given to {team.Partner.Name} and has no priority", TaskTyping.LeftOut(typed, team), StringComparison.Ordinal);
        Assert.Equal("", TaskTyping.LeftOut(new TypedTask { Title = "Call Sam", AssignedTo = Me }, team));
    }

    // P26

    [Fact]
    public void Mail_to_a_client_with_two_addresses_goes_to_both()
    {
        var client = new Client { Id = "c", Name = "Karoo Coffee", ContactPerson = "Thandi", Email = "thandi@karoo.co.za, accounts@karoo.co.za" };
        Assert.Equal(["thandi@karoo.co.za", "accounts@karoo.co.za"], Recipients.Of(client).Select(p => p.Address));
        Assert.Equal(new MailPerson("Thandi", "thandi@karoo.co.za"), Assert.Single(Recipients.Of(client with { Email = "thandi@karoo.co.za" })));
        Assert.Empty(Recipients.Of(client with { Email = null }));
    }

    // P29, P33, P34

    [Fact]
    public void The_board_is_only_held_by_a_sort()
    {
        Assert.True(ProjectList.CanReorderBoard(new ProjectLayout { Group = TaskGroup.DueDate }));
        Assert.False(ProjectList.CanReorder(new ProjectLayout { Group = TaskGroup.DueDate }));
        Assert.False(ProjectList.CanReorderBoard(new ProjectLayout { Sort = TaskSort.DueDate }));
    }

    [Theory]
    [InlineData(9, 30, 10, 30)]
    [InlineData(22, 59, 23, 59)]
    [InlineData(23, 30, 23, 59)]
    public void An_entry_ends_an_hour_on_but_never_past_its_day(int hour, int minute, int endHour, int endMinute) =>
        Assert.Equal(new TimeOnly(endHour, endMinute), CalendarEvents.EndOf(new TimeOnly(hour, minute)));

    [Theory]
    [InlineData("https://bosveld.co.za/brief", true)]
    [InlineData("mailto:sam@site.co.za", true)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("ms-msdt:/id", false)]
    public void Only_web_and_mail_links_are_opened(string link, bool opens) => Assert.Equal(opens, WebLinks.CanOpen(new Uri(link)));

    // P35

    [Fact]
    public void Renewals_name_no_countrys_test_and_put_business_kinds_first()
    {
        Assert.Equal(RenewalKind.Contract, RenewalRules.PlannerKinds[0]);
        Assert.Equal(Enum.GetValues<RenewalKind>().Where(k => !RenewalRules.IsWebsite(k)).Order(), RenewalRules.PlannerKinds.Order());
        Assert.DoesNotContain(RenewalRules.PlannerKinds, k => RenewalRules.KindLabel(k) == "MOT");
    }
}
