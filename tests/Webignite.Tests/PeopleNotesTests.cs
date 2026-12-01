using System.Security.Cryptography;
using Webignite.Core.Alerts;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>People notes, the PA's little black book: last in touch, keeping in touch, birthdays ahead, hints.</summary>
public sealed class PeopleNotesTests
{
    private static readonly DateOnly Today = new(2026, 11, 30);

    private static Person Grace(int months = 3, DateOnly? snoozed = null) => new()
    {
        Id = "grace", Name = "Grace Whitfield", Emails = [new ContactWay("Work", "grace@whitfield.example")],
        KeepInTouchMonths = months, TouchSnoozedUntil = snoozed, Preferences = ["Lunch never before 1pm", "Allergic to nuts"],
    };

    private static MailSummary Mail(DateOnly day, string from, string to = "me@mercer.example") => new()
    {
        AccountId = "a", Folder = "INBOX", Uid = (uint)day.DayNumber, Date = new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero),
        From = new MailPerson(null, from), To = [new MailPerson(null, to)],
    };

    private static CalendarEvent Meeting(DateOnly day, params string[] who) => new() { Id = "m" + day.DayNumber, Title = "Lunch", Date = day, Attendees = who };

    [Fact]
    public void A_brief_line_has_their_preferences_notes_and_assistant()
    {
        var daniel = new Person
        {
            Id = "d", Name = "Daniel Ashby", Preferences = ["Allergic to nuts", "Likes drawings printed"], Notes = "Prefers mornings.",
            Assistant = new PersonAssistant("Chloe Hart", "chloe@ashbycole.example", null),
        };
        Assert.Equal("Allergic to nuts · Likes drawings printed. Prefers mornings. Their assistant is Chloe Hart (chloe@ashbycole.example).", PeopleNotes.ForBrief(daniel));
        Assert.Equal("On site most mornings.", PeopleNotes.ForBrief(new Person { Id = "t", Name = "Tom Reid", Notes = " On site most mornings. " }));
        Assert.Equal("Their assistant is ben@lowe.example, 0113 496 0115.",
            PeopleNotes.ForBrief(new Person { Id = "h", Name = "Hannah Lowe", Assistant = new PersonAssistant(" ", "ben@lowe.example", "0113 496 0115") }));
        Assert.Null(PeopleNotes.ForBrief(new Person { Id = "n", Name = "Nobody", Assistant = new PersonAssistant(null, null, null) }));
    }

    [Fact]
    public void Last_in_touch_is_the_latest_mail_either_way_or_meeting_up_to_today()
    {
        var mail = new[] { Mail(Today.AddDays(-50), "grace@whitfield.example"), Mail(Today.AddDays(-20), "me@mercer.example", "GRACE@whitfield.example"), Mail(Today.AddDays(-2), "someone@else.example") };
        Assert.Equal(Today.AddDays(-20), PeopleNotes.LastInTouch(Grace(), mail, [], Today));
        var meetings = new[] { Meeting(Today.AddDays(-5), "Grace Whitfield"), Meeting(Today.AddDays(3), "Grace Whitfield") };
        Assert.Equal(Today.AddDays(-5), PeopleNotes.LastInTouch(Grace(), mail, meetings, Today)); // the one coming up doesn't count yet
        Assert.Null(PeopleNotes.LastInTouch(Grace(), [], [], Today));
    }

    [Fact]
    public void Due_to_keep_in_touch_when_it_has_been_that_long_or_never()
    {
        Assert.True(PeopleNotes.IsDue(Grace(), null, Today));
        Assert.True(PeopleNotes.IsDue(Grace(), Today.AddMonths(-3), Today));
        Assert.False(PeopleNotes.IsDue(Grace(), Today.AddMonths(-3).AddDays(5), Today));
        Assert.False(PeopleNotes.IsDue(Grace(months: 0), null, Today)); // no reminder chosen
        Assert.False(PeopleNotes.IsDue(Grace(snoozed: Today.AddDays(5)), null, Today));
        Assert.True(PeopleNotes.IsDue(Grace(snoozed: Today), null, Today)); // the snooze has run out
    }

    [Fact]
    public void The_list_puts_the_longest_ago_first()
    {
        var priya = Grace(1) with { Id = "priya", Name = "Priya Shah" };
        var due = PeopleNotes.Due([priya, Grace()], p => p.Id == "priya" ? Today.AddMonths(-2) : null, Today);
        Assert.Equal(["grace", "priya"], due.Select(d => d.Person.Id));
    }

    [Fact]
    public void Birthdays_show_two_weeks_ahead_with_the_age_when_the_year_is_known()
    {
        var people = new[]
        {
            Grace() with { Birthday = new Birthday(9, 12, 1990) },
            Grace() with { Id = "sam", Name = "Sam Mercer", Birthday = new Birthday(14, 12) },
            Grace() with { Id = "alex", Name = "Alex Mercer", Birthday = new Birthday(20, 12) },
        };
        var ahead = PeopleNotes.BirthdaysAhead(people, Today);
        Assert.Equal(["grace", "sam"], ahead.Select(a => a.Person.Id));
        Assert.Equal(36, ahead[0].Age);
        Assert.Null(ahead[1].Age);
        Assert.Equal("Grace Whitfield's birthday is on 9 Dec (36)", PeopleNotes.BirthdayTitle(ahead[0], Today));
    }

    [Fact]
    public void A_leap_day_birthday_falls_on_the_28th_in_other_years()
    {
        Assert.Equal(new DateOnly(2027, 2, 28), PeopleNotes.Next(new Birthday(29, 2), Today));
        Assert.True(PeopleNotes.IsReal(new Birthday(29, 2)));
        Assert.False(PeopleNotes.IsReal(new Birthday(29, 2, 2023)));
        Assert.False(PeopleNotes.IsReal(new Birthday(31, 4)));
    }

    [Fact]
    public void The_birthday_picker_wants_both_day_and_month()
    {
        Assert.Equal((null, null), PeopleNotes.Make(null, null, ""));
        Assert.Equal(new Birthday(14, 3, 1981), PeopleNotes.Make(14, 3, "1981").Birthday);
        Assert.NotNull(PeopleNotes.Make(14, null, "").Problem);
        Assert.NotNull(PeopleNotes.Make(31, 2, "").Problem);
        Assert.NotNull(PeopleNotes.Make(1, 1, "eighty").Problem);
        Assert.Equal("14 March 1981", PeopleNotes.Show(new Birthday(14, 3, 1981)));
    }

    [Fact]
    public void Notes_make_a_short_hint_and_a_meeting_finds_who_has_them()
    {
        Assert.Equal("Notes on Grace: Lunch never before 1pm · Allergic to nuts", PeopleNotes.Hint(Grace()));
        Assert.Null(PeopleNotes.Hint(Grace() with { Preferences = [] }));
        Assert.Single(PeopleNotes.WithNotesAt([Grace()], Meeting(Today, "grace@whitfield.example")));
        Assert.Empty(PeopleNotes.WithNotesAt([Grace()], Meeting(Today, "Tom Reid")));
    }

    [Fact]
    public void Preferences_are_tidied_a_line_each()
    {
        var tidy = ContactRules.Tidy(Grace() with { Preferences = ["  Takes coffee black \n\n- Allergic to nuts\nallergic to nuts"], Assistant = new PersonAssistant(" ", "", null) });
        Assert.Equal(["Takes coffee black", "Allergic to nuts"], tidy.Preferences);
        Assert.Null(tidy.Assistant);
    }

    [Fact]
    public void An_assistant_s_address_is_checked()
    {
        var problems = ContactRules.Check(Grace() with { Assistant = new PersonAssistant("Ben", "not an address", null) });
        Assert.Contains(problems, p => p.Contains("assistant", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(-3, "Last in touch 3 days ago")]
    [InlineData(-21, "Last in touch 3 weeks ago")]
    [InlineData(-120, "Last in touch 4 months ago")]
    public void Last_in_touch_reads_plainly(int days, string said) => Assert.Equal(said, PeopleNotes.LastText(Today.AddDays(days), Today));

    [Fact]
    public void The_sweep_tells_a_contact_s_birthday_two_weeks_ahead()
    {
        var found = Sweeps.Check(new SweepFacts { Contacts = [Grace() with { Birthday = new Birthday(9, 12) }] }, new DateTimeOffset(Today.ToDateTime(new TimeOnly(9, 0))));
        var alert = Assert.Single(found, a => a.Kind == AlertKind.Birthday);
        Assert.Equal("grace", Sweeps.Link(alert).Id);
        Assert.Contains("Allergic to nuts", alert.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_morning_sweep_has_a_keep_in_touch_line()
    {
        var result = new MorningResult { Day = Today, TouchChecked = true, Touch = [new TouchPerson("grace", "Grace Whitfield", null, null)] };
        Assert.Equal("Keep in touch with Grace Whitfield", MorningLines.Touch(result));
        Assert.True(MorningLines.HasAnything(result));
        Assert.Equal("2 people to keep in touch with", MorningLines.Touch(result with { Touch = [.. result.Touch, new TouchPerson("p", "Priya", null, null)] }));
        Assert.Null(MorningLines.Touch(result with { TouchChecked = false }));
    }

    [Fact]
    public void The_morning_card_has_keep_in_touch_and_briefs_together()
    {
        var result = new MorningResult
        {
            Day = Today, TouchChecked = true, Touch = [new TouchPerson("grace", "Grace Whitfield", null, null)],
            BriefsChecked = true, Briefs = [new BriefMeeting("e1", "Greenway call", Today.AddDays(1), new TimeOnly(10, 0))],
        };
        Assert.Equal(["Keep in touch with Grace Whitfield", "Briefs ready for 1 meeting tomorrow"], MorningLines.All(result));
        Assert.Equal("Keep in touch with Grace Whitfield. Briefs ready for 1 meeting tomorrow. Click to see it on My day.", MorningLines.Note(result));
        Assert.True(MorningLines.HasAnything(result with { TouchChecked = false }));
        Assert.True(new MorningSweepSettings().KeepInTouch && new MorningSweepSettings().MeetingBriefs);
    }

    [Fact]
    public void Contacts_change_on_the_person_as_stored_now()
    {
        var folder = Directory.CreateTempSubdirectory("webignite-notes-").FullName;
        try
        {
            using var store = new LocalStore(Path.Combine(folder, "c.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
            var contacts = new ContactService(store);
            contacts.Save(Grace());
            contacts.Change("grace", p => p with { Notes = "Met at the RIBA dinner" });
            var snoozed = contacts.Change("grace", p => p with { TouchSnoozedUntil = Today.AddDays(14) });
            Assert.Equal("Met at the RIBA dinner", snoozed?.Notes);
            Assert.Equal(Today.AddDays(14), contacts.Get("grace")?.TouchSnoozedUntil);
            Assert.Equal(["Lunch never before 1pm", "Allergic to nuts"], contacts.Get("grace")?.Preferences);
            Assert.Null(contacts.Change("nobody", p => p));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
    }
}
