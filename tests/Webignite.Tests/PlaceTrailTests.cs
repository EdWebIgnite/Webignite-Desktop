using Webignite.Core.Layout;

namespace Webignite.Tests;

/// <summary>The back arrow's trail through the whole app.</summary>
public sealed class PlaceTrailTests
{
    private static readonly AppPlace Overview = new("Overview", ""), Invoices = new("Invoices", ""), Invoice = new("Invoices", "inv1"), Mail = new("Mail", "inbox"), Client = new("Clients", "c1");

    private static PlaceTrail Visited(params AppPlace[] places)
    {
        var trail = new PlaceTrail();
        foreach (var place in places)
            trail.Visit(place);
        return trail;
    }

    [Fact]
    public void Back_goes_on_to_the_very_first_place_and_forward_comes_back_again()
    {
        var trail = Visited(Overview, Invoices, Invoice, Invoice, Mail);
        List<AppPlace> shown = [];
        bool Show(AppPlace place)
        {
            shown.Add(place);
            return true;
        }
        while (trail.Back(Show))
        {
        }
        Assert.Equal([Invoice, Invoices, Overview], shown);
        Assert.False(trail.CanGoBack);
        Assert.True(trail.Forward(Show));
        Assert.Equal(Invoices, trail.Now);

        // Somewhere new from here: there is no forward any more, and back is where that was left from.
        trail.Visit(Client);
        Assert.False(trail.CanGoForward);
        trail.Back(Show);
        Assert.Equal(Invoices, trail.Now);
    }

    [Fact]
    public void A_place_that_is_gone_is_passed_over()
    {
        var trail = Visited(Overview, Client, Mail);
        Assert.True(trail.Back(place => place != Client));
        Assert.Equal(Overview, trail.Now);
        Assert.False(Visited(Client, Mail).Back(_ => false));
    }

    [Fact]
    public void Closing_what_was_open_counts_as_going_back_but_going_to_a_page_again_does_not()
    {
        // Closed with its own Back or Esc: the arrow then goes before the list, not into the invoice again.
        var closed = Visited(Overview, Invoices, Invoice, Invoices);
        closed.Back(_ => true);
        Assert.Equal(Overview, closed.Now);

        // Opened straight from Overview, the list is a place not seen before.
        var straight = Visited(Overview, Invoice, Invoices);
        straight.Back(_ => true);
        Assert.Equal(Invoice, straight.Now);

        var toAndFro = Visited(Mail, Invoices, Mail);
        toAndFro.Back(_ => true);
        Assert.Equal(Invoices, toAndFro.Now);
    }

    [Fact]
    public void Only_the_last_hundred_are_kept()
    {
        var trail = Visited([.. Enumerable.Range(0, 150).Select(n => new AppPlace("Notes", $"n{n}"))]);
        var steps = 0;
        while (trail.Back(_ => true))
            steps++;
        Assert.Equal(PlaceTrail.Most, steps);
    }
}
