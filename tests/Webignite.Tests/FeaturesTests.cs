using Webignite.Core.Layout;
using Webignite.Core.Sync;

namespace Webignite.Tests;

/// <summary>Settings, Features: switches for the whole workspace, on unless switched off.</summary>
public sealed class FeaturesTests
{
    [Fact]
    public void Every_feature_is_on_until_switched_off()
    {
        var settings = new FeatureSettings();
        Assert.All(FeatureCatalogue.All, f => Assert.True(settings.Has(f.Feature)));
    }

    [Fact]
    public void A_feature_switched_off_and_on_again_is_on_with_nothing_left_behind()
    {
        var off = new FeatureSettings().With(Feature.Time, on: false);
        Assert.False(off.Has(Feature.Time));
        Assert.Equal(["time"], off.Off);
        // Switching it off twice keeps one.
        Assert.Equal(["time"], off.With(Feature.Time, on: false).Off);

        var on = off.With(Feature.Time, on: true);
        Assert.True(on.Has(Feature.Time));
        Assert.Empty(on.Off);
        Assert.Equal(new FeatureSettings(), on);
    }

    [Fact]
    public void A_switch_from_a_newer_version_is_kept()
    {
        var settings = new FeatureSettings { Off = ["forms"] }.With(Feature.Time, on: false).With(Feature.Time, on: true);
        Assert.Equal(["forms"], settings.Off);
    }

    [Fact]
    public void Switches_are_the_same_whatever_order_they_were_switched_in()
    {
        Assert.Equal(new FeatureSettings { Off = ["time", "forms"] }, new FeatureSettings { Off = ["forms", "time"] });
        Assert.NotEqual(new FeatureSettings { Off = ["time"] }, new FeatureSettings());
    }

    [Fact]
    public void An_assistant_is_offered_a_features_tools_only_while_it_is_on()
    {
        var off = new FeatureSettings().With(Feature.Time, on: false);
        Assert.True(FeatureCatalogue.OffersTool(new FeatureSettings(), "log_time"));
        Assert.False(FeatureCatalogue.OffersTool(off, "log_time"));
        Assert.False(FeatureCatalogue.OffersTool(off, "list_time"));
        // A tool that belongs to no feature is always offered.
        Assert.True(FeatureCatalogue.OffersTool(off, "list_clients"));
    }

    [Fact]
    public void The_switches_are_shared_and_each_feature_is_listed_once_with_a_line()
    {
        Assert.True(SharedSettings.IsShared(FeatureCatalogue.SettingName));
        Assert.Equal(Enum.GetValues<Feature>().Order(), FeatureCatalogue.All.Select(f => f.Feature).Order());
        Assert.Equal(FeatureCatalogue.All.Count, FeatureCatalogue.All.Select(f => f.Key).Distinct().Count());
        Assert.All(FeatureCatalogue.All, f => Assert.False(string.IsNullOrWhiteSpace(f.Line)));
    }

    [Fact]
    public void The_personal_assistant_tools_are_offered_to_assistants_only_while_switched_on()
    {
        foreach (var tool in new[] { "card_spends", "friday_reconcile", "month_end" })
        {
            Assert.False(PaSwitch.OffersTool(false, tool));
            Assert.True(PaSwitch.OffersTool(true, tool));
        }
        // The rest of the day-to-day tools stay, switch or not.
        Assert.True(PaSwitch.OffersTool(false, "my_day"));
        Assert.True(PaSwitch.OffersTool(false, "waiting_to_confirm"));
        // Trips and family went to Clerkwell: no longer among them.
        Assert.DoesNotContain("trips", PaSwitch.AssistantTools);
        Assert.True(PaSwitch.OffersTool(false, "draft_reply"));
    }
}
