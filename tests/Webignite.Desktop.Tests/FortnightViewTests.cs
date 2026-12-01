using Webignite.Core.Calendar;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Step 7: the two weeks ahead in the Calendar, with busy days and clashes.</summary>
public sealed class FortnightViewTests
{
    [Fact]
    public Task Two_weeks_from_today_mark_a_full_day_and_a_clash() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var today = DateOnly.FromDateTime(DateTime.Today);
        app.Services.Settings.Diaries = new DiarySettings { WorkStart = new TimeOnly(11, 0), WorkEnd = new TimeOnly(15, 0) };
        app.Store.SaveEvent(new CalendarEvent { Id = "a", Title = "Board day", Date = today.AddDays(2), Start = new TimeOnly(11, 0), End = new TimeOnly(15, 0) });
        app.Store.SaveEvent(new CalendarEvent { Id = "b", Title = "Dentist", Date = today.AddDays(2), Start = new TimeOnly(12, 0), End = new TimeOnly(12, 30) });
        var calendar = new CalendarViewModel(app.Services);

        calendar.ShowFortnightCommand.Execute(null);

        Assert.True(calendar.IsFortnight && !calendar.IsMonth);
        Assert.Equal(14, calendar.FortnightDays.Count);
        Assert.Equal("Today", calendar.FortnightDays[0].Name);
        Assert.True(calendar.FortnightDays[2].IsOverloaded);
        Assert.Contains("overlap", calendar.FortnightDays[2].Clashes, StringComparison.Ordinal);
        Assert.StartsWith("Busy: ", calendar.FortnightPeaks, StringComparison.Ordinal);
    });
}
