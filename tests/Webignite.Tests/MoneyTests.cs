namespace Webignite.Tests;

public class MoneyTests
{
    [Theory]
    [InlineData("0.005", "0.01")]
    [InlineData("0.015", "0.02")]
    [InlineData("-0.005", "-0.01")]
    [InlineData("12.344", "12.34")]
    public void Cents_rounds_half_away_from_zero(string input, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            Money.Cents(decimal.Parse(input, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Pounds_use_commas_for_thousands() =>
        Assert.Equal("£12,345.60", Currencies.Format(12345.6m, "GBP"));

    [Fact]
    public void Rand_uses_spaces_for_thousands() =>
        Assert.Equal("R\u00a012\u00a0345.60", Currencies.Format(12345.6m, "ZAR"));

    [Fact]
    public void Negative_amounts_put_the_minus_first() =>
        Assert.Equal("-R\u00a050.00", Money.Show(-50m));

    [Fact]
    public void A_currency_the_app_doesnt_know_shows_with_its_code() =>
        Assert.Equal(("AUD\u00a01\u00a0200.00", "R\u00a05.00"), (Currencies.Format(1200m, "aud"), Currencies.Format(5m, "")));

    [Theory]
    [InlineData("R1 250", "1250")]
    [InlineData("1250,50", "1250.50")]
    [InlineData("1,250.50", "1250.50")]
    [InlineData("1.250,50", "1250.50")]
    [InlineData("R 1.250.000,75", "1250000.75")]
    [InlineData(" r 99 ", "99")]
    [InlineData("1,250", "1250")]
    [InlineData("R 12,500", "12500")]
    [InlineData("1,250,000", "1250000")]
    [InlineData("12,5", "12.5")]
    [InlineData("349,99", "349.99")]
    [InlineData("0,125", "0.125")]
    [InlineData("1250,500", "1250.500")]
    [InlineData("£1,250", "1250")]
    [InlineData("€80,50", "80.50")]
    [InlineData("$15", "15")]
    [InlineData("-R 100", "-100")]
    [InlineData("R\u00a01\u00a0234.56", "1234.56")]
    public void Parse_reads_amounts_as_people_type_them(string text, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Money.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    public void Parse_gives_null_for_non_numbers(string text) => Assert.Null(Money.Parse(text));

    [Theory]
    [InlineData(-5000, "-R 5k")]
    [InlineData(-250, "-R 250")]
    [InlineData(1_500_000, "R 1.5m")]
    public void Short_amounts_keep_their_sign(int amount, string expected) =>
        Assert.Equal(expected, Currencies.Short(amount, "ZAR"));
}
