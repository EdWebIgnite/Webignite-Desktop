using Webignite.Core.Calendar;
using Webignite.Core.Layout;
using Webignite.Core.Tools;

namespace Webignite.Tests;

/// <summary>The rules behind the money calculators, the converter, the launcher and the alarms.</summary>
public sealed class NewSmallToolsTests
{
    [Fact]
    public void Vat_goes_on_and_comes_off_to_the_cent()
    {
        Assert.Equal(new VatSplit(1000m, 150m, 1150m), MoneySums.AddVat(1000m, 15));
        Assert.Equal(new VatSplit(1000m, 150m, 1150m), MoneySums.TakeOffVat(1150m, 15));
        var odd = MoneySums.TakeOffVat(99.99m, 15)!;
        Assert.Equal(99.99m, odd.Excluding + odd.Vat);
        Assert.Null(MoneySums.AddVat(10, -1));
    }

    [Fact]
    public void Markup_and_margin_give_the_price_and_each_other()
    {
        Assert.Equal(new PriceSum(100, 125, 25, 25, 20), MoneySums.FromMarkup(100, 25));
        Assert.Equal(new PriceSum(100, 125, 25, 25, 20), MoneySums.FromMargin(100, 20));
        Assert.Equal(-20, MoneySums.FromPrice(100, 80)!.Markup);
        Assert.Null(MoneySums.FromMargin(100, 100));
        Assert.Null(MoneySums.FromMarkup(0, 10));
    }

    [Fact]
    public void A_loan_is_paid_back_in_equal_months()
    {
        // 100 000 over 5 years at 12%: 1% a month over 60 months.
        var loan = MoneySums.Loan(100_000, 12, 60)!;
        Assert.Equal(2224.44m, loan.Monthly);
        Assert.Equal(loan.Total - 100_000, loan.Interest);
        Assert.Equal(new LoanSum(1000, 12_000, 0), MoneySums.Loan(12_000, 0, 12));
        Assert.Equal(0, MoneySums.Loan(100, 0, 3)!.Interest);
        Assert.Null(MoneySums.Loan(100, 10, 0));
    }

    [Fact]
    public void An_hourly_rate_covers_tax_costs_and_weeks_off()
    {
        // (30 000 / 0.75 + 5 000) x 12 = 540 000, over 48 weeks of 25 hours.
        Assert.Equal(450m, MoneySums.Hourly(30_000, 5_000, 25, 25, 4));
        Assert.Equal(45_000m, MoneySums.MonthToInvoice(30_000, 5_000, 25));
        Assert.Null(MoneySums.Hourly(30_000, 0, 100, 25, 4));
        Assert.Null(MoneySums.Hourly(30_000, 0, 25, 25, 52));
    }

    [Theory]
    [InlineData(Measure.Distance, 1, "mi", "km", "1.6093")]
    [InlineData(Measure.Distance, 10, "in", "cm", "25.4")]
    [InlineData(Measure.Weight, 1, "kg", "lb", "2.2046")]
    [InlineData(Measure.Temperature, 100, "°C", "°F", "212")]
    [InlineData(Measure.Temperature, -40, "°F", "°C", "-40")]
    [InlineData(Measure.Area, 1, "ha", "m²", "10\u00a0000")]
    [InlineData(Measure.Distance, 1, "mm", "mi", "0.000000621")]
    public void Units_convert(Measure measure, int amount, string from, string to, string shown)
    {
        var units = Converter.Units(measure);
        Assert.Equal(shown, Converter.Show(Converter.Convert(amount, units.Single(u => u.Sign == from), units.Single(u => u.Sign == to))!.Value));
    }

    [Fact]
    public void Every_measure_has_units_and_goes_there_and_back()
    {
        foreach (var measure in Enum.GetValues<Measure>().Where(m => m != Measure.Money))
        {
            var units = Converter.Units(measure);
            Assert.True(units.Count >= 3);
            foreach (var unit in units)
                Assert.Equal(12.5m, Converter.Convert(Converter.Convert(12.5m, units[0], unit)!.Value, unit, units[0])!.Value, 9);
        }
        Assert.Null(Converter.Convert(decimal.MaxValue, new Unit("a", "a", 1000), new Unit("b", "b", 1)));
    }

    private const string Answer = """{"amount":1.0,"base":"EUR","date":"2026-12-31","rates":{"GBP":0.833,"JPY":172.11,"USD":1.0585,"ZAR":19.1336}}""";

    [Fact]
    public void Exchange_rates_are_read_and_cross_through_the_base()
    {
        var now = new DateTimeOffset(2027, 1, 2, 9, 0, 0, TimeSpan.FromHours(2));
        var rates = ExchangeRates.Read(Answer, now)!;
        Assert.Equal(new DateOnly(2026, 12, 31), rates.Date);
        Assert.Equal(18.08m, Math.Round(rates.Convert(1, "USD", "ZAR")!.Value, 2));
        Assert.Equal(1, rates.Convert(19.1336m, "ZAR", "EUR"));
        Assert.Null(rates.Convert(1, "USD", "XXX"));
        Assert.Equal(["ZAR", "USD", "EUR", "GBP", "JPY"], rates.Currencies().Select(c => c.Code));
        Assert.False(rates.IsStale(now.AddHours(11)));
        Assert.True(rates.IsStale(now.AddHours(12)));
        Assert.True(new ExchangeRates().IsStale(now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>down</html>")]
    [InlineData("[]")]
    [InlineData("""{"base":"EUR","date":"2026-12-31","rates":{}}""")]
    [InlineData("""{"base":1,"date":"2026-12-31","rates":{"ZAR":19}}""")]
    public void An_answer_that_is_not_rates_is_not_kept(string json) => Assert.Null(ExchangeRates.Read(json, DateTimeOffset.Now));

    [Fact]
    public void The_launcher_takes_sites_folders_and_programs_once_each()
    {
        var (list, _) = Launcher.AddWebsite(new LauncherSettings(), "www.fnb.co.za", "a");
        Assert.Equal(new LaunchItem("a", "fnb.co.za", "https://www.fnb.co.za", LaunchKind.Website), Assert.Single(list!.Items));
        Assert.Null(Launcher.AddWebsite(list, "https://www.fnb.co.za/", "b").Changed);
        Assert.Null(Launcher.AddWebsite(list, "not a site", "b").Changed);
        list = Launcher.AddPath(list, @"C:\Program Files\Figma\Figma.exe", LaunchKind.Program, "b").Changed!;
        list = Launcher.AddPath(list, @"D:\Clients\", LaunchKind.Folder, "c").Changed!;
        Assert.Equal(["fnb.co.za", "Figma", "Clients"], list.Items.Select(i => i.Name));

        Assert.Equal(["a", "c", "b"], Launcher.Move(list, "c", -1).Items.Select(i => i.Id));
        Assert.Same(list, Launcher.Move(list, "a", -1));
        Assert.Equal("Bank", Launcher.Rename(list, "a", " Bank ").Items[0].Name);
        Assert.Equal(["a", "b", "c"], Launcher.PutBack(Launcher.Remove(list, "b"), list.Items[1], 1).Items.Select(i => i.Id));
    }

    [Fact]
    public void Programs_are_offered_without_uninstallers_and_repeats() =>
        Assert.Equal(["Figma", "Word"], Launcher.Offered([new("Word", "1"), new("Uninstall Figma", "2"), new("Figma", "3"), new("word", "4"), new("Figma Readme", "5")]).Select(p => p.Name));

    private static Alarm At(int hour, DateTime since, params DayOfWeek[] days) => new() { Id = "x", Time = new TimeOnly(hour, 0), Since = since, Days = days };

    // A Saturday.
    private static readonly DateTime Morning = new(2027, 1, 2, 9, 0, 0);

    [Fact]
    public void An_alarm_goes_off_at_its_next_time_on_its_days()
    {
        Assert.Equal(Morning.AddHours(1), Alarms.Next(At(10, Morning)));
        Assert.Equal(Morning.AddHours(23), Alarms.Next(At(8, Morning)));
        Assert.Equal(new DateTime(2027, 1, 4, 10, 0, 0), Alarms.Next(At(10, Morning, DayOfWeek.Monday)));
        Assert.Equal(new DateTime(2027, 1, 9, 9, 0, 0), Alarms.Next(At(9, Morning, DayOfWeek.Saturday)));
        Assert.Null(Alarms.Next(At(10, Morning) with { On = false }));
    }

    [Fact]
    public void One_that_rang_once_is_off_and_one_that_repeats_waits_for_its_next_day()
    {
        var (after, rings) = Alarms.Due([At(10, Morning), At(10, Morning, DayOfWeek.Saturday, DayOfWeek.Sunday)], Morning.AddHours(1));
        Assert.Equal(2, rings.Count);
        Assert.All(rings, r => Assert.False(r.Missed));
        Assert.False(after[0].On);
        Assert.Equal(Morning.AddHours(25), Alarms.Next(after[1]));
        Assert.Empty(Alarms.Due(after, Morning.AddHours(1)).Rings);
    }

    [Fact]
    public void Missed_days_of_a_repeating_alarm_ring_once_and_say_so()
    {
        var (after, rings) = Alarms.Due([At(10, Morning, [.. Alarms.Week])], Morning.AddYears(1));
        var ring = Assert.Single(rings);
        Assert.True(ring.Missed);
        Assert.Equal(Morning.AddYears(1).Date.AddDays(-1).AddHours(10), ring.At);
        Assert.Equal(Morning.AddYears(1).AddHours(1), Alarms.Next(after[0]));
    }

    [Theory]
    [InlineData("7:30", 7, 30)]
    [InlineData("07h30", 7, 30)]
    [InlineData("0730", 7, 30)]
    [InlineData("7", 7, 0)]
    [InlineData("7.30 pm", 19, 30)]
    [InlineData("12am", 0, 0)]
    public void Times_are_read_as_typed(string typed, int hour, int minute) => Assert.Equal(new TimeOnly(hour, minute), Alarms.Read(typed));

    [Theory]
    [InlineData("")]
    [InlineData("25:00")]
    [InlineData("7:3")]
    [InlineData("13pm")]
    [InlineData("lunch")]
    public void What_is_not_a_time_is_not_read(string typed) => Assert.Null(Alarms.Read(typed));

    [Fact]
    public void Lengths_and_days_read_well()
    {
        Assert.Equal(TimeSpan.FromMinutes(25), Alarms.ReadLength("25"));
        Assert.Equal(TimeSpan.FromSeconds(90), Alarms.ReadLength("1:30"));
        Assert.Null(Alarms.ReadLength("0"));
        Assert.Null(Alarms.ReadLength("1:75"));
        Assert.Equal("1:04:59", Alarms.Clock(new TimeSpan(1, 4, 59)));
        Assert.Equal("00:05.3", Alarms.Clock(TimeSpan.FromSeconds(5.35), tenths: true));
        Assert.Equal("Weekdays", Alarms.DaysText([DayOfWeek.Friday, .. Alarms.Week.Take(4)]));
        Assert.Equal("Mon, Wed", Alarms.DaysText([DayOfWeek.Wednesday, DayOfWeek.Monday]));
    }

    [Fact]
    public void How_far_another_clock_is()
    {
        Assert.Equal("Same time", TimeZones.Apart(Morning, Morning));
        Assert.Equal("2 h behind", TimeZones.Apart(Morning, Morning.AddHours(-2)));
        Assert.Equal("3 h 30 min ahead", TimeZones.Apart(Morning, Morning.AddHours(3.5)));
        Assert.Equal("10 h behind, yesterday", TimeZones.Apart(Morning, Morning.AddHours(-10)));
    }

    [Fact]
    public void A_tool_added_later_stays_off_the_menus_until_pinned()
    {
        var layout = Sidebar.TuckAdded(new SidebarLayout { ToolsTucked = true }, ["tool-Clock"]);
        Assert.True(layout.IsOff("tool-Clock"));
        var pinned = layout with { Off = [] };
        Assert.Same(pinned, Sidebar.TuckAdded(pinned, ["tool-Clock"]));
    }

    [Fact]
    public void A_new_row_on_top_opens_once_over_a_saved_layout()
    {
        var saved = new SectionLayout { Order = ["mail", "todo"], Open = ["mail"] };
        var layout = Sections.Reconcile(saved, ["glance", "todo", "mail"], ["glance"], ["glance"]);
        Assert.Equal(["glance", "mail", "todo"], layout.Order);
        Assert.Equal(["glance", "mail"], layout.Open);
        // Closed and moved afterwards, it stays as it was left.
        var moved = Sections.Toggle(Sections.MoveTo(layout, "glance", 3), "glance");
        Assert.Equal(moved.Order, Sections.Reconcile(moved, ["glance", "todo", "mail"], ["glance"], ["glance"]).Order);
        Assert.False(Sections.Reconcile(moved, ["glance", "todo", "mail"], ["glance"], ["glance"]).IsOpen("glance"));
    }
}
