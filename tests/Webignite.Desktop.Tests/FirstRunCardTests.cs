using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The first-run card: offered once on empty real data, it names you and sets up the diaries.</summary>
public sealed class FirstRunCardTests
{
    [Fact]
    public Task Answering_names_you_gives_each_person_a_diary_and_it_does_not_come_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var part = new MainFirstRunPart(app.Services);
        MainFirstRunPart.OfferAtStart = true;
        try
        {
            // It belongs to the personal assistant tools: off, it isn't offered.
            part.OfferIfNew();
            Assert.False(part.Showing);
            app.Services.Settings.PaTools = true;
            part.OfferIfNew();
            Assert.True(part.Showing);
            part.MyName = "Jo Ndlovu";
            part.WorkFor = "Sam Mercer, Alex Mercer";
            part.FamilyDiary = true;
            part.Start = "11:00";
            part.End = "15:00";
            part.TheirZoneName = "UK";
            part.MyZoneName = "South Africa";
            part.SaveCommand.Execute(null);

            Assert.False(part.Showing);
            Assert.Equal("Jo Ndlovu", app.Services.Me().Name);
            Assert.Equal(["Sam", "Alex", "Family"], app.Services.Settings.Diaries.Calendars.Select(c => c.Name));
            part.OfferIfNew();
            Assert.False(part.Showing);
        }
        finally
        {
            MainFirstRunPart.OfferAtStart = false;
        }
    });

    [Fact]
    public Task Nothing_is_saved_until_it_is_whole_and_skip_closes_it_for_good() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var part = new MainFirstRunPart(app.Services);
        part.Show();
        part.MyName = "";
        part.SaveCommand.Execute(null);
        Assert.True(part.Showing);
        Assert.StartsWith("Write your name", part.Message, StringComparison.Ordinal);

        part.SkipCommand.Execute(null);
        Assert.False(part.Showing);
        Assert.True(app.Services.Settings.FirstRunDone);
    });
}
