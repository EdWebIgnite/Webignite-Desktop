using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Step 16: the family page on the demo.</summary>
public sealed class FamilyPageTests
{
    [Fact]
    public Task The_demo_reminds_of_the_dentist_and_the_birthday_gift_and_puts_a_date_in_the_family_diary() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        var today = DateOnly.FromDateTime(DateTime.Today);
        DemoLoader.LoadIfEmpty(demo, today);
        var family = new FamilyViewModel(demo);

        Assert.Contains(family.Reminders, r => r.Title.StartsWith("Noah's Dentist tomorrow", StringComparison.Ordinal));
        var birthday = Assert.Single(family.Reminders, r => r.IsBirthday);
        birthday.BoughtCommand.Execute(null);
        Assert.DoesNotContain(family.Reminders, r => r.IsBirthday);
        Assert.True(demo.UndoLast());
        Assert.Contains(family.Reminders, r => r.IsBirthday);

        var swim = family.Coming.First(c => c.Title == "Ella: Swimming");
        swim.PutInDiaryCommand.Execute(null);
        Assert.Contains(demo.Store.ListEvents(today, today.AddDays(8)), e => e.Title == "Ella: Swimming" && e.Calendar == "family");
        Assert.True(family.Coming.First(c => c.Title == "Ella: Swimming").InDiary);
    });

    [Fact]
    public Task A_family_date_is_added() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var family = new FamilyViewModel(app.Services) { Title = "Parents' evening", Date = DateTime.Today.AddDays(3), Time = "18:00" };
        family.AddCommand.Execute(null);
        Assert.Contains(family.Coming, c => c.Title == "Parents' evening" && c.Detail.StartsWith("18:00", StringComparison.Ordinal));
    });
}
