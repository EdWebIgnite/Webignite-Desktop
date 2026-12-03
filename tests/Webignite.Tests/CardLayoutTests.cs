using Webignite.Core.Layout;

namespace Webignite.Tests;

public sealed class CardLayoutTests
{
    [Fact]
    public void A_card_folds_hides_and_comes_back_without_touching_the_others()
    {
        var layout = new CardLayout().Fold("overview.sweep", true).Fold("overview.sweep", true).Hide("overview.today", true);

        Assert.True(layout.IsFolded("overview.sweep"));
        Assert.Single(layout.Folded);
        Assert.True(layout.IsHidden("overview.today"));
        Assert.False(layout.IsHidden("overview.sweep"));

        layout = layout.Fold("overview.sweep", false).Hide("overview.today", false);
        Assert.Empty(layout.Folded);
        Assert.Empty(layout.Hidden);
    }

    [Fact]
    public void A_dragged_height_is_kept_within_bounds_and_can_be_put_back()
    {
        var layout = new CardLayout().Height("overview.requests", 20).Height("overview.today", 5000).Height("overview.diary", 420);

        Assert.Equal(CardLayout.MinHeight, layout.HeightOf("overview.requests"));
        Assert.Equal(CardLayout.MaxHeight, layout.HeightOf("overview.today"));
        Assert.Equal(420, layout.HeightOf("overview.diary"));
        Assert.Null(layout.Height("overview.diary", null).HeightOf("overview.diary"));
    }
}
