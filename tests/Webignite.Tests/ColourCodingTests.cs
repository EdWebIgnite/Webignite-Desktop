using Webignite.Core.Calendar;
using Webignite.Core.Layout;
using Webignite.Core.Projects;
using Webignite.Core.Sync;

namespace Webignite.Tests;

/// <summary>Colour-coding: the shared colour list, each thing's default and change, the entry kind guess and readable ink.</summary>
public sealed class ColourCodingTests
{
    [Fact]
    public void The_presets_are_a_balanced_set_with_the_brand_colours_and_distinct_codes()
    {
        Assert.InRange(ColourLibrary.Presets.Count, 16, 20);
        foreach (var brand in new[] { "#586BA4", "#324376", "#F5DD90", "#F68E5F", "#F76C5E" })
            Assert.Contains(ColourLibrary.Presets, c => c.Hex == brand);
        Assert.Equal(ColourLibrary.Presets.Count, ColourLibrary.Presets.Select(c => c.Hex).Distinct().Count());
        Assert.All(ColourLibrary.Presets, c => Assert.Equal(c.Hex, ColourLibrary.Hex(c.Hex)));
    }

    [Fact]
    public void Colours_are_kept_as_upper_case_codes_and_anything_else_is_refused()
    {
        Assert.Equal("#AABBCC", ColourLibrary.Hex("abc"));
        Assert.Equal("#12AB9F", ColourLibrary.Hex(" #12ab9f "));
        Assert.Null(ColourLibrary.Hex("blue"));
        Assert.Null(ColourLibrary.Hex("#12345"));
        Assert.Null(ColourLibrary.Hex(null));
    }

    [Fact]
    public void Adding_a_colour_puts_it_after_the_presets_once_and_removing_it_can_be_undone_in_place()
    {
        var none = new ColourLibrarySettings();
        var one = ColourLibrary.Add(none, "#123456", "Navy ink");
        var two = ColourLibrary.Add(one, "#abcdef");
        Assert.Equal([("#123456", "Navy ink"), ("#ABCDEF", "#ABCDEF")], two.Mine.Select(c => (c.Hex, c.Name)));
        Assert.Equal(ColourLibrary.Presets.Count + 2, ColourLibrary.All(two).Count);
        Assert.Equal("#ABCDEF", ColourLibrary.All(two)[^1].Hex);

        // Already in the list (a preset or one's own), or not a colour: nothing changes.
        Assert.Same(two, ColourLibrary.Add(two, "#123456"));
        Assert.Same(two, ColourLibrary.Add(two, "#586ba4"));
        Assert.Same(two, ColourLibrary.Add(two, "not a colour"));

        var renamed = ColourLibrary.Rename(two, "#ABCDEF", "  Pale sky ");
        Assert.Equal("Pale sky", ColourLibrary.NameOf(renamed, "#abcdef"));
        Assert.Equal("Smart blue", ColourLibrary.NameOf(renamed, "#586BA4"));

        var (removed, colour, at) = ColourLibrary.Remove(renamed, "#123456");
        Assert.Equal(("#123456", 0), (colour!.Hex, at));
        Assert.Equal(["#ABCDEF"], removed.Mine.Select(c => c.Hex));
        Assert.Equal(["#123456", "#ABCDEF"], ColourLibrary.Restore(removed, colour, at).Mine.Select(c => c.Hex));
        // A preset can't be removed.
        Assert.Null(ColourLibrary.Remove(renamed, "#586BA4").Removed);
    }

    [Fact]
    public void Removing_a_colour_in_use_leaves_the_things_in_it_as_they_are()
    {
        var library = ColourLibrary.Add(new ColourLibrarySettings(), "#123456");
        var coding = ColourCoding.WithTag(new ColourCodingSettings(), "Urgent", "#123456");
        _ = ColourLibrary.Remove(library, "#123456");
        Assert.Equal("#123456", ColourCoding.TagColour(coding, "urgent"));
    }

    [Fact]
    public void Ink_is_black_or_white_whichever_reads_better()
    {
        Assert.Equal(ColourInk.Dark, ColourInk.On("#F5DD90"));
        Assert.Equal(ColourInk.Dark, ColourInk.On("#FFFFFF"));
        Assert.Equal(ColourInk.Light, ColourInk.On("#324376"));
        Assert.Equal(ColourInk.Light, ColourInk.On("#000000"));
        Assert.Equal(ColourInk.Dark, ColourInk.On("not a colour"));
        // Every preset carries writing that passes for large text at least.
        foreach (var preset in ColourLibrary.Presets)
        {
            var back = Webignite.Core.Tools.Colours.Parse(preset.Hex)!.Value;
            var ink = Webignite.Core.Tools.Colours.Parse(ColourInk.On(preset.Hex))!.Value;
            Assert.True(Webignite.Core.Tools.Colours.Contrast(back, ink) >= 3, preset.Name);
        }
    }

    private static CalendarEvent Entry(string title, string? link = null, string? place = null, bool personal = false) =>
        new() { Id = CalendarEvent.NewId(), Title = title, Date = new DateOnly(2026, 12, 1), JoinLink = link, Location = place, Private = personal };

    [Fact]
    public void The_kind_is_guessed_from_the_entry()
    {
        Assert.Equal(EventKind.Call, EventKinds.Guess(Entry("Pipeline review", link: "https://zoom.us/j/1")));
        Assert.Equal(EventKind.Call, EventKinds.Guess(Entry("Call with Daniel")));
        Assert.Equal(EventKind.Visit, EventKinds.Guess(Entry("Kestrel: site meeting", place: "Kestrel, Manchester")));
        Assert.Equal(EventKind.Travel, EventKinds.Guess(Entry("Train to York")));
        Assert.Equal(EventKind.School, EventKinds.Guess(Entry("Ella's parents' evening")));
        Assert.Equal(EventKind.Personal, EventKinds.Guess(Entry("Dentist", personal: true)));
        Assert.Equal(EventKind.Meeting, EventKinds.Guess(Entry("Quarterly planning")));
        Assert.Equal(EventKind.Family, EventKinds.Guess(Entry("Grandma Jean visits"), familyDiary: true));
        Assert.Equal(EventKind.Family, EventKinds.Guess(Entry("Lunch", place: "The Swan"), familyDiary: true));
        // A family diary's school run is still school, its flight still travel.
        Assert.Equal(EventKind.School, EventKinds.Guess(Entry("Nursery pick-up"), familyDiary: true));
        Assert.Equal(EventKind.Travel, EventKinds.Guess(Entry("Flight to Faro"), familyDiary: true));
        // A task due is a deadline.
        Assert.Equal(EventKind.Deadline, EventKinds.Of(new AgendaItem(new DateOnly(2026, 12, 1), AgendaKind.ProjectTask, "Send the deck", null, "t1"), false));
    }

    [Fact]
    public void The_agenda_carries_each_entry_s_diary_and_kind()
    {
        var entry = Entry("Pipeline review", link: "https://teams.example/1") with { Calendar = "sam" };
        var item = Agenda.Build(entry.Date, entry.Date, [entry], [], []).Single();
        Assert.Equal(("sam", EventKind.Call), (item.Calendar, item.EventKind));
    }

    [Fact]
    public void Each_thing_starts_in_its_default_and_a_change_can_be_put_back()
    {
        var none = new ColourCodingSettings();
        Assert.Null(ColourCoding.AreaColour(none, "Mail"));
        var mail = ColourCoding.WithArea(none, "Mail", "#f68e5f");
        Assert.Equal("#F68E5F", ColourCoding.AreaColour(mail, "Mail"));
        Assert.Null(ColourCoding.AreaColour(ColourCoding.WithArea(mail, "Mail", null), "Mail"));

        Assert.Equal(EventKinds.DefaultColour(EventKind.Call), ColourCoding.KindColour(none, EventKind.Call));
        var calls = ColourCoding.WithKind(none, EventKind.Call, "#123456");
        Assert.True(ColourCoding.KindChanged(calls, EventKind.Call));
        Assert.Equal("#123456", ColourCoding.KindColour(calls, EventKind.Call));
        // Picking the default again keeps nothing, so it follows the default.
        Assert.False(ColourCoding.KindChanged(ColourCoding.WithKind(calls, EventKind.Call, EventKinds.DefaultColour(EventKind.Call)), EventKind.Call));
        Assert.Equal(EventKinds.All.Count, EventKinds.All.Select(EventKinds.DefaultColour).Distinct().Count());

        // A label starts in a preset from its name, the same whatever its letter case.
        Assert.Equal(ColourCoding.TagColour(none, "Hosting"), ColourCoding.TagColour(none, "hosting "));
        Assert.Contains(ColourLibrary.Presets, p => p.Hex == ColourCoding.TagColour(none, "Hosting"));
        Assert.Equal("#ABCDEF", ColourCoding.TagColour(ColourCoding.WithTag(none, "Hosting", "#abcdef"), "HOSTING"));

        Assert.Equal("#E07AA6", ColourCoding.PersonDefault(5, family: true));
        Assert.NotEqual(ColourCoding.PersonDefault(0, false), ColourCoding.PersonDefault(1, false));
        Assert.NotEqual(ColourCoding.CompanyDefault(0), ColourCoding.CompanyDefault(1));
    }

    [Fact]
    public void Chips_take_the_diary_s_the_person_s_or_the_kind_s_colour_with_the_person_s_stripe()
    {
        var sam = new Principal("sam", "Sam", "#586BA4");
        var family = new Principal("family", "The family", "#E07AA6", Family: true);
        var samsDiary = new DiaryCalendar("sam", "Sam", "#111111");
        var familyDiary = new DiaryCalendar("home", "Home", "#222222", Family: true);
        Assert.Equal(sam, ColourCoding.PersonOf([sam, family], samsDiary));
        Assert.Equal(family, ColourCoding.PersonOf([sam, family], familyDiary));
        Assert.Null(ColourCoding.PersonOf([sam], new DiaryCalendar("work", "Work", "#333333")));

        var entry = new AgendaItem(new DateOnly(2026, 12, 1), AgendaKind.Event, "Zoom", new TimeOnly(10, 0), "e1") { Calendar = "sam", EventKind = EventKind.Call };
        var task = new AgendaItem(new DateOnly(2026, 12, 1), AgendaKind.Task, "Send the deck", null, "t1");
        var byDiary = new ColourCodingSettings();
        Assert.Equal("#111111", ColourCoding.ChipColour(byDiary, entry, samsDiary, sam));
        Assert.Null(ColourCoding.ChipColour(byDiary, task, null, null));
        Assert.Equal("#586BA4", ColourCoding.StripeColour(entry, sam, "#111111"));
        Assert.Equal("#586BA4", ColourCoding.ChipColour(byDiary with { ChipsBy = ChipColouring.Person }, entry, samsDiary, sam));
        var byKind = byDiary with { ChipsBy = ChipColouring.Kind };
        Assert.Equal(EventKinds.DefaultColour(EventKind.Call), ColourCoding.ChipColour(byKind, entry, samsDiary, sam));
        Assert.Equal(EventKinds.DefaultColour(EventKind.Deadline), ColourCoding.ChipColour(byKind, task, null, null));
    }

    [Fact]
    public void Old_project_colours_are_kept_and_any_colour_can_be_picked()
    {
        static Project P(string colour) => new() { Id = "p", Name = "Amos Website", Colour = colour };
        Assert.Equal("Red", ProjectLooks.ColourOf(P("Red")));
        Assert.Equal("BlueGreen", ProjectLooks.ColourOf(P("Teal")));
        // Category colour names, as older projects and the demo had, land on the nearest of the 16.
        Assert.Equal("BlueGreen", ProjectLooks.ColourOf(P("teal")));
        Assert.Equal("Purple", ProjectLooks.ColourOf(P("purple")));
        Assert.Equal("CoolGrey", ProjectLooks.ColourOf(P("grey")));
        Assert.Equal("#ABCDEF", ProjectLooks.ColourOf(P("#abcdef")));
        Assert.Equal(ProjectLooks.ColourFor("Amos Website"), ProjectLooks.ColourOf(P("Mauve")));
        Assert.Equal(ProjectLooks.ColourFor("Amos Website"), ProjectLooks.ColourOf(P("")));
    }

    [Fact]
    public void The_colour_list_and_colour_coding_go_to_the_other_PC()
    {
        Assert.True(SharedSettings.IsShared(ColourLibrary.SettingName));
        Assert.True(SharedSettings.IsShared(ColourCoding.SettingName));
    }
}
