using Webignite.Core.Calendar;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Settings, the third pass of docs/bug-review.md, as the person meets it on the page.</summary>
public sealed class SettingsThirdPassPageTests
{
    [Fact] // S49
    public Task Taking_a_diary_out_can_be_undone_with_all_that_went_with_it() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Action? undo = null;
        app.Services.ShowNote = (_, _, act) => undo = act;
        DiaryCalendar[] both = [new("thandi", "Thandi", "red") { GoogleId = "thandi@group" }, new("sam", "Sam", "teal")];
        app.Services.Settings.Diaries = app.Services.Settings.Diaries with { Calendars = both };
        var page = new SettingsDiariesViewModel(app.Services, () => { }) { MyName = "Eddie", Diaries = "Sam" };
        page.SaveCommand.Execute(null);
        Assert.Equal("Saved. The diary Thandi was taken out.", page.Message);
        Assert.Equal(["sam"], app.Services.Settings.Diaries.Calendars.Select(c => c.Key));
        undo!();
        Assert.Equal(both, app.Services.Settings.Diaries.Calendars);
        Assert.Equal("Thandi, Sam", page.Diaries);
    });

    [Fact] // S52
    public Task Waiting_for_xero_can_be_stopped_and_says_so_until_then() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        using var settings = new SettingsViewModel(app.Services);
        settings.SignInToXero = async cancel =>
        {
            await Task.Delay(Timeout.Infinite, cancel);
            return [];
        };
        settings.ClientId = "0123456789ABCDEF0123456789ABCDEF";
        var connecting = settings.ConnectCommand.ExecuteAsync(null);
        settings.LoadShared(); // something came in from the other PC
        Assert.StartsWith("Finish signing in to Xero", settings.XeroStatus, StringComparison.Ordinal);
        settings.StopConnectingCommand.Execute(null);
        await connecting;
        Assert.Equal(("Stopped. Connect again when you're ready.", true), (settings.XeroStatus, settings.ConnectCommand.CanExecute(null)));
    });

    [Fact] // S53
    public Task The_ChatGPT_step_isnt_done_while_the_tunnel_doesnt_run() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.ChatGptTunnel = app.Services.Settings.ChatGptTunnel with { On = true };
        Assert.False(app.Services.ChatGpt.HasReached);
        var guide = new MainViewModel(app.Services).WelcomePart;
        guide.StartGuide();
        while (guide.GuideStep.Key != "chatgpt")
            guide.GuideNextCommand.Execute(null);
        Assert.False(guide.GuideStepDone);
    });

    [Fact] // S54
    public Task Colours_changed_on_the_other_PC_show_in_settings() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Diaries = app.Services.Settings.Diaries with { Calendars = [new("sam", "Sam", "teal")] };
        using var settings = new SettingsViewModel(app.Services);
        settings.Open("colours");
        var row = Assert.Single(settings.Colours.Diaries);
        settings.LoadShared();
        Assert.Same(row, Assert.Single(settings.Colours.Diaries)); // nothing changed: the rows stay
        app.Services.Settings.Diaries = app.Services.Settings.Diaries with { Calendars = [new("sam", "Sam", "red")] };
        settings.LoadShared();
        Assert.Equal("red", Assert.Single(settings.Colours.Diaries).Colour);
    });
}
