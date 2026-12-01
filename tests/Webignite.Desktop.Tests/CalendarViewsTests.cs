using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Calendar: Month, Week and Diary are three views of one page, one at a time, and the last one used comes back.</summary>
public sealed class CalendarViewsTests
{
    [Fact]
    public Task Month_week_and_diary_show_one_at_a_time() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var calendar = new CalendarViewModel(app.Services);

        Assert.True(calendar.IsMonth);
        calendar.ShowDiaryViewCommand.Execute(null);
        Assert.True(calendar.IsDiary && !calendar.IsWeek && !calendar.IsMonth && calendar.Diary is not null && !calendar.ShowsOwnHeader);
        calendar.ShowWeekCommand.Execute(null);
        Assert.True(calendar.IsWeek && !calendar.IsDiary && calendar.Diary is null && calendar.ShowsOwnHeader);
        calendar.ShowMonthCommand.Execute(null);
        Assert.True(calendar.IsMonth && !calendar.IsWeek && !calendar.IsDiary);
    });

    [Fact]
    public Task The_diary_view_comes_back_next_time_at_the_day_asked_for() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var day = DateOnly.FromDateTime(DateTime.Today).AddDays(10);
        new CalendarViewModel(app.Services).ShowDiary(day);

        var again = new CalendarViewModel(app.Services);
        Assert.True(again.IsDiary);
        again.ShowDiary(day);
        Assert.True(again.Diary!.Left.Date == day || again.Diary.Right.Date == day);
    });

    [Fact]
    public Task The_view_picker_names_the_view_and_only_month_and_week_step() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var calendar = new CalendarViewModel(app.Services);

        Assert.True(calendar is { ViewName: "Month", ShowsStepper: true } && calendar.BigTitle == calendar.MonthTitle);
        calendar.ShowWeekCommand.Execute(null);
        Assert.True(calendar is { ViewName: "Week", ShowsStepper: true } && calendar.BigTitle.Length > 0);
        calendar.ShowFortnightCommand.Execute(null);
        Assert.True(calendar is { ViewName: "Two weeks", ShowsStepper: false, BigTitle: "The next two weeks" });
        calendar.ShowDiaryViewCommand.Execute(null);
        Assert.True(calendar is { ViewName: "Diary", ShowsStepper: false, ShowsOwnHeader: false });
        Assert.Equal(7, calendar.WeekdayHeads.Count);
    });

    [Fact]
    public void The_old_diary_page_opens_the_calendar() =>
        Assert.Equal(Page.Calendar, MainViewModel.NowIn(Page.Diary));
}
