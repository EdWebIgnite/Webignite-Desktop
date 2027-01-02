using Webignite.Core.Layout;

namespace Webignite.Tests;

/// <summary>The rules behind the side menu and the dock section of docs/bug-review.md.</summary>
public sealed class SideMenuRulesTests
{
    [Fact] // X111
    public void The_menu_goes_on_from_what_is_on_screen()
    {
        var open = new SidebarLayout();
        Assert.Equal(SidebarMode.Icons, Sidebar.Toggle(open).Mode);
        Assert.Equal(SidebarMode.Icons, Sidebar.Showing(open, narrow: true));
        // Narrow, open shows as icons: the next is tucked away, then icons again, and never the same twice.
        var layout = open;
        for (var i = 0; i < 6; i++)
        {
            var next = Sidebar.Toggle(layout, narrow: true);
            Assert.NotEqual(Sidebar.Showing(layout, narrow: true), Sidebar.Showing(next, narrow: true));
            layout = next;
        }
    }

    [Fact] // X122
    public void Planners_headings_stay_folded_over_a_restart_and_a_group_that_is_gone_doesnt()
    {
        var saved = new SidebarLayout { Folded = [Sidebar.PlannerWork, "mail", "gone"] };
        Assert.Equal([Sidebar.PlannerWork, "mail"], Sidebar.Reconcile(saved, "mail", "planner").Folded);
    }

    [Fact] // X114
    public void What_is_saved_on_the_dock_but_not_showing_keeps_its_place()
    {
        string[] saved = ["Overview", "Mail", "Files", "Time", "Notes"];
        string[] shown = ["Overview", "Mail", "Notes"];
        Assert.Equal(["Overview", "Notes", "Mail", "Files", "Time"], DockPages.Kept(saved, shown, ["Overview", "Notes", "Mail"]));
        Assert.Equal(["Overview", "Files", "Time", "Notes"], DockPages.Kept(saved, shown, ["Overview", "Notes"]));
        Assert.Equal(["Overview", "Mail", "Files", "Time", "Notes", "Studio"], DockPages.Kept(saved, shown, [.. shown, "Studio"]));
        // Nothing saved yet: the usual ones.
        Assert.Equal(DockPages.Usual, DockPages.Kept(null, DockPages.Usual, DockPages.Usual));
    }
}
