using Webignite.Core.Calendar;

namespace Webignite.Tests;

public sealed class DayHoursTests
{
    private static TimeOnly T(int h, int m = 0) => new(h, m);

    [Fact]
    public void Overlapping_items_sit_side_by_side_and_the_rest_take_the_whole_width()
    {
        var places = DayHours.Place([(T(9, 30), T(10, 30)), (T(10), T(11)), (T(13), T(14))]);

        Assert.Equal((0, 2), (places[0].Lane, places[0].Lanes));
        Assert.Equal((1, 2), (places[1].Lane, places[1].Lanes));
        Assert.True(places[0].Overlaps && places[1].Overlaps);
        Assert.Equal((0, 1), (places[2].Lane, places[2].Lanes));
        Assert.False(places[2].Overlaps);
    }

    [Fact]
    public void One_after_another_is_no_clash_and_a_lane_is_used_again_once_free()
    {
        var back = DayHours.Place([(T(9), T(10)), (T(10), T(11))]);
        Assert.All(back, p => Assert.Equal(1, p.Lanes));

        var chain = DayHours.Place([(T(9), T(12)), (T(9), T(10)), (T(10), T(11))]);
        Assert.Equal([0, 1, 1], chain.Select(p => p.Lane));
        Assert.All(chain, p => Assert.Equal(2, p.Lanes));
    }

    [Fact]
    public void Something_with_no_end_is_drawn_half_an_hour_long()
    {
        Assert.Equal(T(14, 30), DayHours.EndOf(T(14), null));
        Assert.Equal(T(15, 15), DayHours.EndOf(T(14), T(15, 15)));
        Assert.Equal(T(23, 59), DayHours.EndOf(T(23, 45), null));
    }

    [Fact]
    public void The_hours_shown_are_the_working_day_stretched_to_fit()
    {
        Assert.Equal((8, 18), DayHours.Shown([(T(9), T(10))]));
        Assert.Equal((7, 20), DayHours.Shown([(T(7, 30), T(8)), (T(19), T(19, 30))]));
    }

    [Fact]
    public void A_drop_lands_on_the_nearest_quarter_hour_and_a_moved_meeting_keeps_its_length()
    {
        Assert.Equal(T(10), DayHours.TimeAt(88, 8, 44));
        Assert.Equal(T(10, 15), DayHours.TimeAt(99, 8, 44));
        Assert.Equal(T(8), DayHours.TimeAt(-30, 8, 44));
        Assert.Equal((T(14), (TimeOnly?)T(15, 30)), DayHours.Moved(T(9), T(10, 30), T(14)));
        Assert.Equal((T(14), (TimeOnly?)null), DayHours.Moved(T(9), null, T(14)));
    }
}
