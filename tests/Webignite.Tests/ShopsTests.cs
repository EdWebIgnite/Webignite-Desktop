using Webignite.Core.Finance;
using Webignite.Core.People;

namespace Webignite.Tests;

/// <summary>Shop names with several spellings: how bank text is matched to the shops the person named, and where it counts.</summary>
public sealed class ShopsTests
{
    private static readonly ShopSettings Named = new()
    {
        Shops =
        [
            new Shop("Pret A Manger") { Spellings = ["PRET A MANGER", "PRET*A*MANGER"] },
            new Shop("Travis Perkins") { Spellings = ["TRAVIS PERKINS", "TP ONLINE", "travisperkins.co.uk"] },
            new Shop("Tesco") { Spellings = ["TESCO*"] },
            new Shop("Tesco Express") { Spellings = ["TESCO EXPRESS"] },
        ],
    };

    private static MoneyEntry Spend(string id, string party, string? category, int daysAgo = 1, string company = "studio", decimal amount = 10m) => new()
    {
        Id = id, Kind = EntryKind.Expense, Date = new DateOnly(2026, 11, 30).AddDays(-daysAgo), Amount = amount, Party = party, Category = category,
        CardId = "c1", CompanyId = company,
    };

    [Theory]
    [InlineData("PRET*A*MANGER LDN", "PRET A MANGER LDN")]
    [InlineData("  Pret-a-Manger, (London) ", "PRET A MANGER LONDON")]
    [InlineData("Café Nero #12", "CAFÉ NERO 12")]
    [InlineData("", "")]
    public void Text_is_normalised_to_upper_case_words(string text, string normal) => Assert.Equal(normal, Shops.Normalise(text));

    [Theory]
    [InlineData("PRET A MANGER 123 LONDON", "PRET A MANGER")]
    [InlineData("AMZN MKTP UK*1A2B3", "AMZN MKTP UK")]
    [InlineData("3 MOBILE TOP UP", "MOBILE TOP UP")]
    [InlineData("Costa", "COSTA")]
    public void The_fallback_keeps_the_text_before_the_first_digit(string raw, string clean) => Assert.Equal(clean, Shops.Clean(raw));

    [Fact]
    public void A_spelling_matches_whole_words_anywhere_in_the_text()
    {
        Assert.True(Shops.Matches("PRET A MANGER 123 LONDON", "PRET A MANGER"));
        Assert.True(Shops.Matches("CARD PAYMENT TO PRET A MANGER LDN", "Pret a Manger"));
        Assert.True(Shops.Matches("TP ONLINE 88214", "TP ONLINE"));
        Assert.False(Shops.Matches("TPX ONLINE", "TP ONLINE"), "not part of a word");
        Assert.False(Shops.Matches("PRETAMANGER", "PRET A MANGER"), "the words must be there");
        Assert.False(Shops.Matches("SHELL", "SHELLEY"));
        Assert.False(Shops.Matches("ANYTHING", "*"), "too short to mean anything");
    }

    [Fact]
    public void A_star_stands_for_anything()
    {
        Assert.True(Shops.Matches("PRETAMANGER", "PRET*A*MANGER"));
        Assert.True(Shops.Matches("PRET*A*MANGER LDN", "PRET*A*MANGER"));
        Assert.True(Shops.Matches("PRET A MANGER", "PRET*A*MANGER"));
        Assert.True(Shops.Matches("TESCOSTORES 2231", "TESCO*"));
        Assert.True(Shops.Matches("SQ *COFFEE HOUSE", "*COFFEE HOUSE"));
        Assert.False(Shops.Matches("ATESCO", "TESCO*"), "the start is still a word start");
    }

    [Fact]
    public void Names_come_from_the_spellings_the_longest_winning_and_the_name_counts_too()
    {
        Assert.Equal("Pret A Manger", Shops.NameFor("PRET*A*MANGER LDN", Named));
        Assert.Equal("Pret A Manger", Shops.NameFor("PRETAMANGER 0042", Named));
        Assert.Equal("Pret A Manger", Shops.NameFor("Pret A Manger", Named));
        Assert.Equal("Travis Perkins", Shops.NameFor("WWW.TRAVISPERKINS.CO.UK", Named));
        Assert.Equal("Tesco", Shops.NameFor("TESCO STORES 3321", Named));
        Assert.Equal("Tesco Express", Shops.NameFor("TESCO EXPRESS LEEDS", Named)); // longer than TESCO*
        Assert.Null(Shops.NameFor("COSTA COFFEE", Named));
        Assert.Null(Shops.NameFor("PRET A MANGER", new ShopSettings()));
    }

    [Fact]
    public void A_spelling_can_be_a_domain()
    {
        Assert.True(Shops.IsDomain("travisperkins.co.uk"));
        Assert.True(Shops.IsDomain("pret.co.uk"));
        Assert.False(Shops.IsDomain("TP ONLINE"));
        Assert.False(Shops.IsDomain("PRET*A*MANGER"));
    }

    [Fact]
    public void Shops_are_compared_by_their_given_name_else_by_the_fallback()
    {
        Assert.Equal(Shops.Key("Pret A Manger", Named), Shops.Key("PRET*A*MANGER LDN", Named));
        Assert.Equal(Shops.Key("Costa"), Shops.Key("COSTA 1234 LEEDS"));
        Assert.NotEqual(Shops.Key("Pret A Manger"), Shops.Key("PRET*A*MANGER LDN")); // with no shop, LDN keeps them apart
        Assert.Equal("Pret A Manger", Shops.Show("PRET A MANGER 123 LONDON", Named));
        Assert.Equal("PRET A MANGER 123 LONDON", Shops.Raw("PRET A MANGER 123 LONDON", Named));
        Assert.Null(Shops.Raw("Pret A Manger", Named));
        Assert.Equal("COSTA 1234", Shops.Show("COSTA 1234", Named));
    }

    [Fact]
    public void Both_show_on_one_line_and_a_search_finds_either()
    {
        Assert.Equal("Pret A Manger · PRET A MANGER 123 LONDON", Shops.Both("PRET A MANGER 123 LONDON", Named));
        Assert.Equal("COSTA 12", Shops.Both("COSTA 12", Named));
        Assert.Null(Shops.Both(" ", Named));
        Assert.True(Shops.Finds("pret", "PRET*A*MANGER LDN", Named));
        Assert.True(Shops.Finds("ldn", "PRET*A*MANGER LDN", Named));
        Assert.True(Shops.Finds("travis perkins", "TP ONLINE 88214", Named));
        Assert.True(Shops.Finds("tp online", "TP ONLINE 88214", Named));
        Assert.False(Shops.Finds("costa", "TP ONLINE 88214", Named));
    }

    [Fact]
    public void Spellings_and_names_are_offered_from_the_bank_s_text()
    {
        Assert.Equal("PRET A MANGER", Shops.SpellingFrom("PRET A MANGER 123 LONDON"));
        Assert.Equal("PRET*A*MANGER LDN", Shops.SpellingFrom("Pret*A*Manger LDN"));
        Assert.Equal("Pret A Manger", Shops.NameFrom("PRET A MANGER 123 LONDON"));
    }

    [Fact]
    public void Adding_merges_into_a_shop_of_the_same_name_and_removing_takes_it_off()
    {
        var shops = Shops.Add(new ShopSettings(), "Pret A Manger", ["PRET-A-MANGER LTD", "pret-a-manger ltd", "*", "PRET A MANGER"]);
        Assert.Equal(["PRET-A-MANGER LTD"], Assert.Single(shops.Shops).Spellings); // the name itself already counts
        shops = Shops.Add(shops, "pret a manger", ["PRET*A*MANGER", "Pret A Manger"]);
        Assert.Equal(["PRET-A-MANGER LTD", "PRET*A*MANGER"], Assert.Single(shops.Shops).Spellings);
        shops = Shops.RemoveSpelling(shops, "Pret A Manger", "PRET-A-MANGER LTD");
        Assert.Equal(["PRET*A*MANGER"], Assert.Single(shops.Shops).Spellings);
        Assert.Empty(Shops.Remove(shops, "PRET A MANGER").Shops);
    }

    [Fact]
    public void Each_shop_counts_its_spends_by_every_spelling()
    {
        var spends = new[] { Spend("1", "PRET A MANGER 12", "Office"), Spend("2", "PRET*A*MANGER LDN", "Office"), Spend("3", "TESCO EXPRESS", "Office"), Spend("4", "TESCO 99", "Office") };
        Assert.Equal(2, Shops.Count(Named.Shops[0], Named, spends));
        Assert.Equal(1, Shops.Count(Named.Shops[2], Named, spends));
        Assert.Equal(1, Shops.Count(Named.Shops[3], Named, spends));
    }

    [Fact]
    public void Look_alike_texts_not_covered_yet_are_offered_to_group()
    {
        var ideas = Shops.Alike(["COSTA 1234 LEEDS", "COSTA 99 YORK", "COSTA COFFEE LEEDS", "PRET A MANGER 12", "PRET A MANGER 13", "SHELL 4", "UBER TRIP"], Named);
        var costa = Assert.Single(ideas);
        Assert.Equal("Costa", costa.Name);
        Assert.Equal(["COSTA 1234 LEEDS", "COSTA 99 YORK", "COSTA COFFEE LEEDS"], costa.Spellings.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Category_suggestions_count_every_spelling_as_one_shop()
    {
        var history = new[] { Spend("a", "Pret A Manger", "Office", 9), Spend("b", "PRET A MANGER 0231 LEEDS", "Office", 16) };
        var spend = Spend("x", "PRET*A*MANGER LDN", "Other");
        Assert.Null(CategorySuggestions.Suggest(spend, history));
        var suggestion = CategorySuggestions.Suggest(spend, history, Named)!;
        Assert.Equal("Office", suggestion.Category);
        Assert.True(suggestion.Sure);
        Assert.Equal("Pret A Manger has been Office 2 of 2 times", suggestion.Why);
        Assert.Equal("PRET*A*MANGER LDN", spend.Party);

        // The fallback alone ties the store number and town to the name.
        Assert.Equal("Office", CategorySuggestions.Suggest(Spend("y", "PRET A MANGER 0555 YORK", "Other"), history)!.Category);
    }

    [Fact]
    public void Receipts_match_the_shop_by_its_spellings_and_its_domain()
    {
        static ReceiptCandidate Mail(string name, string address, string subject = "Your order", string text = "") =>
            new("m", name, address, subject, text, new DateOnly(2026, 11, 29), "receipt.pdf");
        Assert.Null(ReceiptMatching.ShopMatch(Mail("TP Online", "noreply@tp-online.example"), "TRAVISPERKINS 0412"));
        Assert.Equal("from Travis Perkins", ReceiptMatching.ShopMatch(Mail("TP Online", "noreply@tp-online.example"), "TRAVISPERKINS.CO.UK 0412", Named));
        Assert.Equal("from Travis Perkins", ReceiptMatching.ShopMatch(Mail("Orders", "orders@mail.travisperkins.co.uk"), "Travis Perkins", Named));
        Assert.Equal("from Pret A Manger", ReceiptMatching.ShopMatch(Mail("Pret", "receipts@pret.example"), "PRET*A*MANGER LDN", Named));
        Assert.Equal("names Pret A Manger", ReceiptMatching.ShopMatch(Mail("Receipts", "noreply@payments.example", "Your receipt", "Thanks for visiting Pret A Manger"), "PRET*A*MANGER LDN", Named));

        var spend = Spend("tp", "TRAVIS PERKINS 0412 LEEDS", null, amount: 418.60m);
        var mail = Mail("TP Online", "noreply@tp-online.example", "Your order confirmation", "Order total £418.60");
        Assert.False(ReceiptMatching.Score(mail, spend)!.Confident);
        var sure = ReceiptMatching.Score(mail, spend, Named)!;
        Assert.True(sure.Confident);
        Assert.Contains("from Travis Perkins", sure.Why, StringComparison.Ordinal);
        Assert.True(Assert.Single(ReceiptMatching.Match([mail], [spend], null, Named)).Confident);
    }

    [Fact]
    public void The_other_company_check_counts_every_spelling_as_one_shop()
    {
        var companies = new CompanySettings { Companies = [new Company("studio", "Mercer Studio Ltd", "blue"), new Company("homes", "Northfield Homes Ltd", "green")] };
        var history = new[] { Spend("h1", "TRAVISPERKINS.CO.UK", "Equipment", 30, "homes"), Spend("h2", "TRAVIS PERKINS 0412", "Equipment", 40, "homes") };
        var timber = Spend("t", "TP ONLINE 88214", "Equipment");
        Assert.Empty(Cards.WrongCompanies([timber], [.. history, timber], companies));
        var flag = Assert.Single(Cards.WrongCompanies([timber], [.. history, timber], companies, Named));
        Assert.Equal("homes", flag.ShouldBe);
        Assert.StartsWith("Travis Perkins is usually Northfield Homes Ltd's", flag.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void The_bank_s_text_stays_on_the_spend_and_goes_back_on_show_when_the_shop_goes()
    {
        var spend = Spend("x", "PRET*A*MANGER LDN", "Other");
        var shops = Shops.Add(new ShopSettings(), "Pret A Manger", [Shops.SpellingFrom(spend.Party!)]);
        Assert.Equal("Pret A Manger", Shops.Show(spend.Party, shops));
        Assert.Equal("PRET*A*MANGER LDN", spend.Party);
        var gone = Shops.Remove(shops, "Pret A Manger");
        Assert.Equal("PRET*A*MANGER LDN", Shops.Show(spend.Party, gone));
        Assert.Null(Shops.Raw(spend.Party, gone));
        Assert.Equal("PRET*A*MANGER LDN", spend.Party);
    }

    [Fact]
    public void The_personal_sheet_keeps_the_bank_s_text_beside_the_shop_name()
    {
        var cards = new CardSettings { Cards = [new Card("c1", "Capital on Tap")] };
        var sheet = Cards.PersonalSheet(cards, [Spend("p", "PRET A MANGER 123 LONDON", Cards.Personal, 0)], new DateOnly(2026, 11, 30), Named);
        var lines = sheet.TrimEnd().Split('\n');
        Assert.Equal("Date,Card,Where,As on the statement,Note,Amount", lines[0]);
        Assert.Equal("2026-11-30,Capital on Tap,Pret A Manger,PRET A MANGER 123 LONDON,,10.00", lines[1]);
    }
}
