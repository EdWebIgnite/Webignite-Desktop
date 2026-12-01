using Avalonia;
using Avalonia.Media;
using Webignite.Core.Calendar;
using Webignite.Core.Layout;
using Webignite.Core.Projects;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Colour-coding on the pages: a project's colour, diaries on the calendar's chips, the top bar's areas, labels.</summary>
public sealed class ColourCodingPageTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private static Color? ColourOf(IBrush? brush) => (brush as ISolidColorBrush)?.Color;

    [Fact]
    public Task A_project_takes_any_colour_from_the_list_and_undo_puts_the_old_one_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Action? undo = null;
        app.Services.ShowNote = (_, _, action) => undo = action;
        var project = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Launch", Colour = "Red" }).Saved!;
        using var page = new ProjectsViewModel(app.Services);
        page.OpenProject(project.Id);
        Assert.Equal("Red", page.EditColour);
        Assert.Contains(page.ColourChoices, c => c.Hex == "#F68E5F");

        page.PickColourCommand.Execute("#f68e5f");

        Assert.Equal("#F68E5F", app.Services.Projects.Projects().Single().Colour);
        Assert.Equal(("#F68E5F", "#F68E5F"), (page.EditColour, page.EditColourCode));
        Assert.Equal(Color.Parse("#F68E5F"), ColourOf((IBrush?)ProjectColours.Brush.Convert(page.EditColour, typeof(IBrush), null, System.Globalization.CultureInfo.InvariantCulture)));
        undo!();
        Assert.Equal("Red", app.Services.Projects.Projects().Single().Colour);
        Assert.Equal("Red", page.EditColour);
    });

    [Fact]
    public Task A_diary_s_colour_shows_on_its_chips_and_by_kind_a_call_is_the_call_colour() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.ShowNote = (_, _, _) => { };
        app.Services.Settings.Team = app.Services.Team() with { People = [new("sam", "Sam", "#586BA4")] };
        app.Services.Settings.Diaries = new DiarySettings { Calendars = [new("sam", "Sam", "#586BA4"), new("work", "Work", "#2A9D8F")] };
        app.Store.SaveEvent(new CalendarEvent { Id = "e1", Title = "Pipeline review", Date = Today, Start = new TimeOnly(10, 0), End = new TimeOnly(11, 0), Calendar = "work", JoinLink = "https://zoom.example/1" });

        var colours = new SettingsColoursViewModel(app.Services);
        colours.Diaries.Single(d => d.Name == "Work").PickCommand.Execute("#F76C5E");
        Assert.Equal("#F76C5E", app.Services.Settings.Diaries.Calendars.Single(c => c.Key == "work").Colour);

        var week = new PlannerViewModel(app.Services);
        var chip = week.Days[0].Timed.Single().Item;
        Assert.NotNull(chip.Look);
        var back = ColourOf(chip.Look!.Back)!.Value;
        Assert.Equal((0xF7, 0x6C, 0x5E), (back.R, back.G, back.B));
        Assert.True(back.A < 255);
        // A diary that is nobody's has its own colour down the edge too.
        Assert.Equal(Color.Parse("#F76C5E"), ColourOf(chip.Look.Stripe));

        colours.ChipsBy = SettingsColoursViewModel.ChipChoices.Single(c => c.Value == ChipColouring.Kind);
        var byKind = new PlannerViewModel(app.Services).Days[0].Timed.Single().Item.Look!;
        Assert.Equal(Color.Parse(EventKinds.DefaultColour(EventKind.Call)), ColourOf(byKind.Stripe));

        // The chip shows the look over its kind's own.
        var shown = new AgendaChip { DataContext = chip };
        Assert.Same(chip.Look.Back, shown.Background);
    });

    [Fact]
    public Task The_top_bar_area_takes_its_own_colour_and_goes_back_to_the_look_s() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Action? undo = null;
        app.Services.ShowNote = (_, _, action) => undo = action;
        var resources = Application.Current!.Resources;
        var colours = new SettingsColoursViewModel(app.Services);
        var mail = colours.Areas.Single(a => a.Name == "Mail");
        Assert.False(mail.Changed);
        Assert.False(resources.ContainsKey("AreaMail"));

        mail.PickCommand.Execute("#F68E5F");

        Assert.Equal("#F68E5F", ColourCoding.AreaColour(app.Services.Settings.ColourCoding, "Mail"));
        Assert.Equal(Color.Parse("#F68E5F"), ColourOf(resources["AreaMail"] as IBrush));
        var changed = colours.Areas.Single(a => a.Name == "Mail");
        Assert.True(changed.Changed);
        Assert.Equal("Back to the look's colours", changed.ResetLabel);

        changed.ResetCommand.Execute(null);
        Assert.Null(ColourCoding.AreaColour(app.Services.Settings.ColourCoding, "Mail"));
        Assert.False(resources.ContainsKey("AreaMail"));

        undo!();
        Assert.Equal(Color.Parse("#F68E5F"), ColourOf(resources["AreaMail"] as IBrush));
        // Leave the app's resources as they were for the other tests.
        AreaColours.Apply(new ColourCodingSettings());
        Assert.False(resources.ContainsKey("AreaMail"));
    });

    [Fact]
    public Task Labels_show_as_chips_in_their_colour_with_readable_writing() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.ShowNote = (_, _, _) => { };
        app.Services.Settings.ColourCoding = ColourCoding.WithTag(new ColourCodingSettings(), "School", "#F5DD90");
        var project = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Family" }).Saved!;
        app.Services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Parents' evening", Tags = ["School", "Book"] });
        using var page = new ProjectsViewModel(app.Services);
        page.OpenProject(project.Id);

        var tags = page.Rows.OfType<TaskRow>().Single().Tags;
        Assert.Equal(["School", "Book"], tags.Select(t => t.Name));
        Assert.Equal(Color.Parse("#F5DD90"), ColourOf(tags[0].Back));
        Assert.Equal(Color.Parse(ColourInk.Dark), ColourOf(tags[0].Ink));
        Assert.Equal(Color.Parse(ColourCoding.TagColour(new ColourCodingSettings(), "Book")), ColourOf(tags[1].Back));
        // The same colour is one brush, however many chips show it.
        Assert.Same(tags[0].Back, page.Chip("school").Back);
    });

    [Fact]
    public Task Your_colours_are_added_and_removed_with_undo_and_offered_by_the_colour_button() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Action? undo = null;
        app.Services.ShowNote = (_, _, action) => undo = action;
        var colours = new SettingsColoursViewModel(app.Services);

        colours.PickNewCommand.Execute("#123456");
        colours.AddColourCommand.Execute(null);
        Assert.Equal(["#123456"], colours.Mine.Select(m => m.Hex));
        colours.Mine[0].Name = "Ink blue";
        colours.Mine[0].KeepCommand.Execute(null);
        Assert.Equal("Ink blue", app.Services.Settings.ColourLibrary.Mine.Single().Name);

        colours.Mine[0].RemoveCommand.Execute(null);
        Assert.Empty(colours.Mine);
        undo!();
        Assert.Equal(["#123456"], colours.Mine.Select(m => m.Hex));

        var was = App.Services;
        App.Services = app.Services;
        try
        {
            var button = new ColourButton { Code = "#123456", ShowAlpha = false };
            var choices = Assert.IsType<ColourChoices>(button.Choices());
            // The picker opens first; under it only the person's own colours, as one small row.
            Assert.True(choices.ShowsPicker);
            Assert.Single(choices.Dots);
            string? picked = null;
            button.PickCommand = new CommunityToolkit.Mvvm.Input.RelayCommand<string>(c => picked = c);
            choices.Pick("#586BA4");
            Assert.Equal("#586BA4", button.Kept);

            // Any colour can be saved to the person's own.
            var other = new ColourButton { Code = "#0A0B0C", ShowAlpha = false };
            var otherChoices = Assert.IsType<ColourChoices>(other.Choices());
            Assert.True(otherChoices.ShowsPicker);
            otherChoices.AddMine();
            Assert.Contains(app.Services.Settings.ColourLibrary.Mine, c => c.Hex == "#0A0B0C");
        }
        finally
        {
            App.Services = was;
        }
    });
}
