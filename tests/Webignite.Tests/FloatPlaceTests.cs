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
        Assert.Equal(FloatEdge.Right, FloatPlacing.Edge(FloatPlace.Start));
    }

    [Fact]
    public void DroppedNearASideGoesAgainstIt()
    {
        var left = FloatPlacing.Dropped(15, 100, 1200, 800, 38, 46);
        Assert.Equal(0, left.Across);
        Assert.Equal(FloatEdge.Left, FloatPlacing.Edge(left));
        var right = FloatPlacing.Dropped(1150, 100, 1200, 800, 38, 46);
        Assert.Equal(1, right.Across);
    }

    [Fact]
    public void DroppedInTheOpenKeepsItsPlaceWhenTheWindowIsResized()
    {
        var place = FloatPlacing.Dropped(581, 377, 1200, 800, 38, 46);
        Assert.Equal(FloatEdge.None, FloatPlacing.Edge(place));
        var (left, top) = FloatPlacing.Position(place, 838, 600, 38, 46);
        Assert.Equal(400, left, 3);
        Assert.Equal(277, top, 3);
    }

    [Fact]
    public void DroppedOutsideIsKeptInside()
    {
        var place = FloatPlacing.Dropped(-300, 5000, 1200, 800, 38, 46);
        Assert.Equal(0, place.Across);
        Assert.Equal(1, place.Down);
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
