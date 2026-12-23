using Webignite.Core;
using Webignite.Core.Documents;
using Webignite.Core.Layout;

namespace Webignite.Tests;

/// <summary>The Low findings for Settings from docs/bug-review.md, where the rule lives in Core.</summary>
public sealed class SettingsLowFixesTests
{
    [Fact]
    public void A_vat_registration_needs_its_date_rate_and_number()
    {
        var from = new DateOnly(2026, 3, 1);
        Assert.Null(VatRules.RegistrationProblem(from, 15m, "4123456789"));
        Assert.Null(VatRules.RegistrationProblem(from, 15m, "4123 456 789"));
        Assert.Contains("date", VatRules.RegistrationProblem(null, 15m, "4123456789"), StringComparison.Ordinal);
        Assert.Contains("rate", VatRules.RegistrationProblem(from, null, "4123456789"), StringComparison.Ordinal);
        Assert.Contains("rate", VatRules.RegistrationProblem(from, 0m, "4123456789"), StringComparison.Ordinal);
        Assert.Contains("SARS issued", VatRules.RegistrationProblem(from, 15m, " "), StringComparison.Ordinal);
        Assert.Contains("ten digits", VatRules.RegistrationProblem(from, 15m, "123"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_timer_isnt_offered_beside_the_dock_as_it_never_shows_there()
    {
        Assert.DoesNotContain(BarWidget.Timer, DockBar.Offered);
        foreach (var widget in DockBar.Offered)
            Assert.Contains(widget, DockBar.Shown(DockBar.Saved([widget]), []).Left);
    }

    [Theory]
    [InlineData("https://webignite.co.za/terms", true)]
    [InlineData(" http://webignite.co.za ", true)]
    [InlineData("mailto:hello@webignite.co.za", false)]
    [InlineData("ftp://webignite.co.za/terms.pdf", false)]
    [InlineData("webignite.co.za/terms", false)]
    public void A_terms_link_has_to_be_a_web_address(string link, bool fine) => Assert.Equal(fine, MailBrand.IsWebAddress(link));

    [Fact]
    public void A_run_is_listed_whole_or_not_at_all()
    {
        var now = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        // Newest first: 30 changes by Claude, 60 by ChatGPT an hour before, 5 by Claude the day before.
        List<(string Who, DateTimeOffset At)> changes =
        [
            .. Enumerable.Range(0, 30).Select(n => ("Claude", now.AddMinutes(-n))),
            .. Enumerable.Range(0, 60).Select(n => ("ChatGPT", now.AddHours(-2).AddMinutes(-n))),
            .. Enumerable.Range(0, 5).Select(n => ("Claude", now.AddDays(-1).AddMinutes(-n))),
        ];
        Assert.Equal([30, 60], AssistantRuns.Newest(changes, 40, c => c.Who, c => c.At).Select(r => r.Count));
        Assert.Equal([30], AssistantRuns.Newest(changes, 30, c => c.Who, c => c.At).Select(r => r.Count));
    }
}
