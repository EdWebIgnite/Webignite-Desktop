using Webignite.Core.Calendar;
using Webignite.Core.Mail;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Planner picks on the demo: Lists, Plan my day, Meeting briefs and Find a time. Mail only ever opens as a draft.</summary>
public sealed class PlannerPicksPageTests
{
    private static AppServices Demo(TestApp app)
    {
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        return demo;
    }

    /// <summary>Catches a mail opened in Mail, checking nothing is set to happen on sending.</summary>
    private static Func<OutgoingMail?> CatchDrafts(AppServices demo)
    {
        OutgoingMail? opened = null;
        demo.Go.ComposeMailAction = (mail, _, afterSent, beforeSend) =>
        {
            opened = mail;
            Assert.Null(afterSent);
            Assert.Null(beforeSend);
            return true;
        };
        return () => opened;
    }

    private static int Sent(AppServices demo) => demo.Store.ListMailSummaries(DemoLoader.MailAccountId, "Sent").Count;

    [Fact]
    public Task Each_person_has_a_list_and_the_update_is_only_a_draft() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var opened = CatchDrafts(demo);
        var sent = Sent(demo);
        var lists = new PersonListsViewModel(demo);

        Assert.Equal(["Sam", "Alex"], lists.People.Select(p => p.Name));
        Assert.Equal("Sam's list", lists.Heading);
        var samLines = lists.Sections.SelectMany(s => s.Lines).Select(l => l.Title).ToList();
        Assert.Contains("Book Sam's train to London", samLines);
        Assert.Contains("Train to London next week", samLines); // his diary ask by mail
        Assert.Contains("Renew the company's contents insurance", samLines); // done this week

        lists.People[1].PickCommand.Execute(null);
        Assert.Equal("Alex's list", lists.Heading);
        var need = lists.Sections.Single(s => s.Heading == "Need from you").Lines.Select(l => l.Title).ToList();
        Assert.Contains("Get Alex's decision on the audiobook offer", need);
        Assert.Contains("Audiobook offer: need Alex's decision by Friday", need);
        Assert.Contains("Can you move my coffee with Helen?", lists.Sections.Single(s => s.Heading == "In hand").Lines.Select(l => l.Title));

        lists.DraftUpdateCommand.Execute(null);
        var mail = opened();
        Assert.NotNull(mail);
        Assert.Equal("alex@alexmercerbooks.example", Assert.Single(mail.To).Address);
        Assert.StartsWith("Hi Alex,\n\nHere's where your things stand.\n\nDone this week\n", mail.Body, StringComparison.Ordinal);
        Assert.Contains("Need from you\n- ", mail.Body, StringComparison.Ordinal);
        Assert.Contains("- Get Alex's decision on the audiobook offer", mail.Body, StringComparison.Ordinal);
        Assert.Contains("Nothing goes to Alex until you click Send", lists.Message, StringComparison.Ordinal);

        lists.DraftAgendaCommand.Execute(null);
        Assert.Contains(". Sam's list\n", opened()!.Body, StringComparison.Ordinal);
        Assert.Contains(". Alex's list\n", opened()!.Body, StringComparison.Ordinal);
        Assert.Equal(sent, Sent(demo));
    });

    [Fact]
    public Task Plan_my_day_previews_times_and_puts_blocks_in_the_diary_with_undo() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var myDay = new ProjectsViewModel(demo, myDay: true);
        Assert.Null(myDay.PlanDay); // made only when clicked

        myDay.OpenPlanDayCommand.Execute(null);
        var plan = Assert.IsType<PlanDayPart>(myDay.PlanDay);
        plan.PlanNextCommand.Execute(null);
        Assert.NotEmpty(plan.Rows);
        Assert.Matches(@"^\d\d:\d\d–\d\d:\d\d ", plan.Rows[0].Line);
        var day = plan.Day;
        var before = demo.Store.ListEvents(day, day).Count;

        // A line taken off stays out of the diary.
        var left = plan.Rows.Count > 1 ? plan.Rows[^1] : null;
        left?.RemoveCommand.Execute(null);
        var wanted = plan.Rows.Select(r => r.Slot.TaskId).ToList();
        await plan.PutInDiaryCommand.ExecuteAsync(null);

        var blocks = demo.Store.ListEvents(day, day).Where(DayPlan.IsBlock).ToList();
        Assert.Equal(wanted, blocks.OrderBy(b => b.Start).Select(b => b.TaskId));
        Assert.All(blocks, b => Assert.True(b.Private));
        Assert.Empty(plan.Rows);

        // Planned again, those tasks aren't offered a second time.
        plan.SuggestCommand.Execute(null);
        Assert.DoesNotContain(plan.Rows, r => wanted.Contains(r.Slot.TaskId));

        Assert.True(demo.UndoLast());
        Assert.Equal(before, demo.Store.ListEvents(day, day).Count);
        myDay.Dispose();
    });

    [Fact]
    public Task A_meeting_brief_gathers_the_pack_and_its_draft_goes_to_the_diary_s_owner() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var opened = CatchDrafts(demo);
        var sent = Sent(demo);
        var tomorrow = DateOnly.FromDateTime(DateTime.Today).AddDays(1);
        var meeting = demo.Store.ListEvents(tomorrow, tomorrow).Single(e => e.Title == "Greenway Software: pipeline rebuild review");
        var briefs = new MeetingBriefsViewModel(demo);

        briefs.ShowMeeting(meeting.Id);

        Assert.Equal(meeting.Id, briefs.Showing);
        Assert.Contains(briefs.Meetings, m => m.Title == "Discovery call: Fenwick Dental Group");
        Assert.Equal("Greenway Software Ltd", briefs.ClientName);
        Assert.True(briefs.CanJoin);
        Assert.Equal(["Leah Patel, Chief Operating Officer, Greenway Software Ltd", "Priya Shah, Associate consultant, Mercer Sales Systems Ltd"], briefs.People.Select(p => p.Line));
        string Lines(string heading) => string.Join(" | ", briefs.Sections.Single(s => s.Heading == heading).Lines);
        Assert.Contains("Query on invoice MSS-0138", Lines("Last mails"), StringComparison.Ordinal);
        Assert.Contains("MSS-0138: ", Lines("Invoices and quotes"), StringComparison.Ordinal);
        Assert.Contains("The credit on MSS-0138.", Lines("Agenda"), StringComparison.Ordinal);
        Assert.StartsWith("Leah Patel: Wants agendas the day before", Lines("Notes on the people"), StringComparison.Ordinal);
        Assert.Equal("Sam", briefs.SendToName);

        briefs.DraftBriefCommand.Execute(null);
        var mail = opened();
        Assert.NotNull(mail);
        Assert.Equal("sam@mercersales.example", Assert.Single(mail.To).Address);
        Assert.StartsWith("Brief: Greenway Software: pipeline rebuild review", mail.Subject, StringComparison.Ordinal);
        Assert.Contains("Who's coming\n- Leah Patel, Chief Operating Officer, Greenway Software Ltd\n", mail.Body, StringComparison.Ordinal);
        Assert.Equal(sent, Sent(demo));
        Assert.True(briefs.MakePdf() is { Length: > 1000 });
    });

    [Fact]
    public Task The_morning_card_lists_tomorrow_s_briefs_with_open() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var opened = (string?)null;
        demo.Go.OpenBriefAction = id => opened = id;
        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Assert.IsType<MorningCardPart>(myDay.Morning);

        Assert.StartsWith("Briefs ready for ", card.BriefsLine, StringComparison.Ordinal);
        card.ToggleBriefsCommand.Execute(null);
        Assert.NotEmpty(card.BriefRows);
        card.BriefRows[0].OpenCommand.Execute(null);
        Assert.Equal(demo.Settings.Morning.Briefs[0].EventId, opened);

        demo.Settings.MorningSweep = demo.Settings.MorningSweep with { MeetingBriefs = false };
        Assert.False(demo.Settings.MorningSweep.MeetingBriefs);
        myDay.Dispose();
    });

    [Fact]
    public Task Find_a_time_offers_times_drafts_the_mail_and_books_only_on_a_click() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var opened = CatchDrafts(demo);
        var sent = Sent(demo);
        var find = new FindTimeViewModel(demo);

        find.Start(new FindTimeStart { PeopleIds = ["sam", "alex"], Others = [new MailPerson("Daniel Okafor", "daniel@brightwaterlogistics.example")], Title = "Brightwater kick-off rehearsal", Minutes = 60 });

        Assert.InRange(find.Options.Count, FindTime.Fewest, FindTime.Most);
        var events = demo.Store.ListEvents(DateOnly.FromDateTime(DateTime.Today), DateOnly.FromDateTime(DateTime.Today).AddDays(20));
        Assert.All(find.Options, o => Assert.DoesNotContain(events, e => (e.Calendar is "sam" or "alex") && e.Date == o.Option.Day
            && (e.Start is null || e.Start < o.Option.End && (e.End ?? e.Start) > o.Option.Start)));

        find.DraftMailCommand.Execute(null);
        var mail = opened();
        Assert.NotNull(mail);
        Assert.Equal("daniel@brightwaterlogistics.example", Assert.Single(mail.To).Address);
        Assert.Contains("Sam and Alex would like to find a time for brightwater kick-off rehearsal. Would any of these suit?", mail.Body, StringComparison.Ordinal);
        Assert.Contains("All times are in ", mail.Body, StringComparison.Ordinal);
        Assert.Equal(2, demo.Settings.FindTimeOffers.Count);
        Assert.Equal(sent, Sent(demo));

        // Megan answered the demo's offer: the second time is picked, and Book this puts it in Sam's diary, with Undo.
        var playbook = find.Offers.Single(o => o.Title == "Sales playbook call");
        Assert.Contains("picked", playbook.Answer, StringComparison.Ordinal);
        var pick = Assert.Single(playbook.Times, t => t.Picked);
        var offer = demo.Settings.FindTimeOffers.Single(o => o.Id == "demo-offer-playbook");
        var count = demo.Store.ListEvents(offer.Options[1].Day, offer.Options[1].Day).Count;
        await pick.BookCommand.ExecuteAsync(null);

        var booked = demo.Store.ListEvents(offer.Options[1].Day, offer.Options[1].Day).Single(e => e.Title == "Sales playbook call");
        Assert.Equal(("sam", offer.Options[1].Start), (booked.Calendar, booked.Start));
        Assert.Equal(offer.Options[1], demo.Settings.FindTimeOffers.Single(o => o.Id == offer.Id).Booked);
        Assert.Contains("Booked for", find.Offers.Single(o => o.Title == "Sales playbook call").Answer, StringComparison.Ordinal);

        Assert.True(demo.UndoLast());
        Assert.Equal(count, demo.Store.ListEvents(offer.Options[1].Day, offer.Options[1].Day).Count);
        Assert.Null(demo.Settings.FindTimeOffers.Single(o => o.Id == offer.Id).Booked);
    });

    [Fact]
    public Task Find_a_time_is_reached_from_a_meeting_request_a_contact_and_the_calendar() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        FindTimeStart? started = null;
        demo.Go.FindTimeAction = s => started = s;
        var briefOpened = (string?)null;
        demo.Go.OpenBriefAction = id => briefOpened = id;

        var contacts = new ContactsViewModel(demo);
        var tom = contacts.Rows.First(r => r.Person.Name == "Tom Reid");
        contacts.RowMenu(tom).Single(l => l.Header == "Find a time").Run!();
        Assert.Equal("tom@reidbarker.example", started?.Others.Single().Address);

        new CalendarViewModel(demo).FindTimeCommand.Execute(null);
        Assert.Empty(started!.Others);

        var tomorrow = DateOnly.FromDateTime(DateTime.Today).AddDays(1);
        var meeting = demo.Store.ListEvents(tomorrow, tomorrow).First(e => e.Title == "Discovery call: Fenwick Dental Group");
        var item = new AgendaItem(meeting.Date, AgendaKind.Event, meeting.Title, meeting.Start, meeting.Id);
        AgendaMenu.For(demo, item, () => { }).Single(l => l.Header == "Prepare a brief").Run!();
        Assert.Equal(meeting.Id, briefOpened);
    });
}
