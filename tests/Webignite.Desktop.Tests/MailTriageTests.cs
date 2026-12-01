using Webignite.Core.Mail;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Step 11: meeting requests on Overview from the Wants time group, and learning from corrections.</summary>
public sealed class MailTriageTests
{
    private static readonly string[] Answers = ["Accept", "Suggest a time", "Delegate", "Decline"];

    private static AppServices Demo(TestApp app)
    {
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        return demo;
    }

    [Fact]
    public Task Overview_lists_the_demo_s_requests_for_time_each_with_an_answer() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var overview = new OverviewViewModel(demo);

        Assert.True(overview.HasRequests);
        Assert.All(overview.Requests, r => Assert.Contains(r.Answer, Answers));
        overview.Dispose();
    });

    [Fact]
    public Task Family_addresses_come_from_the_family_group_in_contacts() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Assert.Contains("office@stannes.example", MailTriage.FamilyAddresses(Demo(app)));
    });

    [Fact]
    public Task Moving_mail_to_a_group_teaches_it_for_that_sender() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var mail = new MailSummary { AccountId = "a", Folder = "INBOX", Uid = 9, Subject = "Newsletter", From = new MailPerson("Leah", "leah@greenway.example") };

        MailTriage.Learn(demo, [mail], TriageGroup.Decision);

        Assert.Equal(TriageGroup.Decision, Triage.Suggest(mail with { Subject = "Anything" }, demo.Settings.TriageLearned, []));
    });
}
