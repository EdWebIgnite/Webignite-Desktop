using Webignite.Core.Layout;
using Webignite.Core.Mail;

namespace Webignite.Tests;

public sealed class FloatPlaceTests
{
    [Fact]
    public void StartsOnTheRightEdgeHalfwayDown()
    {
        var (left, top) = FloatPlacing.Position(FloatPlace.Start, 1200, 800, 38, 46);
        Assert.Equal(1162, left);
        Assert.Equal(377, top);
    }

    [Fact]
    public void DroppedAnywhereStaysOnTheRightAndKeepsItsHeightWhenResized()
    {
        var place = FloatPlacing.Dropped(377, 800, 46);
        Assert.Equal(1, place.Across);
        var (left, top) = FloatPlacing.Position(place, 838, 600, 38, 46);
        Assert.Equal(800, left);
        Assert.Equal(277, top, 3);
    }

    [Fact]
    public void APlaceSavedInTheOpenBeforeNowSitsOnTheRight()
    {
        var (left, top) = FloatPlacing.Position(new FloatPlace(0.4, 0.5), 1200, 800, 38, 46);
        Assert.Equal(1162, left);
        Assert.Equal(377, top);
    }

    [Fact]
    public void DroppedOutsideIsKeptInside()
    {
        Assert.Equal(1, FloatPlacing.Dropped(5000, 800, 46).Down);
        Assert.Equal(0, FloatPlacing.Dropped(-300, 800, 46).Down);
    }

    [Fact]
    public void ASmallMoveIsStillAClick()
    {
        Assert.False(FloatPlacing.IsDrag(3, 3));
        Assert.True(FloatPlacing.IsDrag(4, 4));
    }

    private static MailAccount Box(string id) => new() { Id = id, Address = id + "@webignite.co.za", DisplayName = id, ImapHost = "i", SmtpHost = "s" };

    [Fact]
    public void MailboxesFollowTheDraggedOrderAndNewOnesGoLast()
    {
        var accounts = new[] { Box("eddie"), Box("accounts"), Box("new") };
        Assert.Equal(["accounts", "eddie", "new"], MailboxOrder.Sort(accounts, ["accounts", "eddie"]).Select(a => a.Id));
        Assert.Equal(["eddie", "accounts", "new"], MailboxOrder.Sort(accounts, null).Select(a => a.Id));
    }

    [Fact]
    public void AMailboxMovesAboveOrBelowAnother()
    {
        string[] shown = ["eddie", "accounts", "jaco"];
        Assert.Equal(["accounts", "eddie", "jaco"], MailboxOrder.Move(shown, "accounts", "eddie", after: false));
        Assert.Equal(["accounts", "jaco", "eddie"], MailboxOrder.Move(shown, "eddie", "jaco", after: true));
        Assert.Equal(shown, MailboxOrder.Move(shown, "eddie", "eddie", after: true));
        Assert.Equal(shown, MailboxOrder.Move(shown, "gone", "eddie", after: true));
    }
}
