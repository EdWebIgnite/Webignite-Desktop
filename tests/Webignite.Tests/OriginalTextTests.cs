using System.Security.Cryptography;
using System.Text.Json;
using Webignite.Core.Alerts;
using Webignite.Core.Finance;
using Webignite.Data;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>
/// The bank's or card's own text is always kept: when a bank rule (or the person) renames a line at import, the
/// statement's text is stored as <see cref="MoneyEntry.Original"/> and shown wherever the bank's text is shown.
/// </summary>
public sealed class OriginalTextTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-original-").FullName;
    private readonly LocalStore store;

    public OriginalTextTests() => store = new LocalStore(Path.Combine(folder, "webignite.db"), new Vault(RandomNumberGenerator.GetBytes(32)));

    public void Dispose()
    {
        store.Dispose();
        Directory.Delete(folder, recursive: true);
    }

    private static readonly ShopSettings Named = new() { Shops = [new Shop("Pret A Manger") { Spellings = ["PRET*A*MANGER"] }] };
    private static readonly CardSettings CardList = new() { Cards = [new Card("cot", "Capital on Tap") { CompanyId = "studio" }] };

    private static MoneyEntry Spend(string id, string party, string? original, string? category = "Software") => new()
    {
        Id = id, Kind = EntryKind.Expense, Date = new DateOnly(2026, 11, 3), Amount = 18.99m, Party = party, Original = original,
        Category = category, CardId = "cot", CompanyId = "studio",
    };

    [Fact]
    public void Original_is_kept_only_when_it_says_something_else()
    {
        Assert.Null(MoneyEntry.OriginalFor("Adobe", "Adobe"));
        Assert.Null(MoneyEntry.OriginalFor(" ", "Adobe"));
        Assert.Null(MoneyEntry.OriginalFor(null, "Adobe"));
        Assert.Equal("ADOBE *CREATIVE CLD", MoneyEntry.OriginalFor(" ADOBE *CREATIVE CLD ", "Adobe"));
        Assert.Equal("ADOBE *CREATIVE CLD", Spend("a", "Adobe", "ADOBE *CREATIVE CLD").AsOnStatement);
        Assert.Equal("Adobe", Spend("a", "Adobe", null).AsOnStatement);
    }

    [Fact]
    public void A_card_statement_line_renamed_by_a_bank_rule_keeps_the_card_s_text()
    {
        var card = new Card("cot", "Capital on Tap") { CompanyId = "studio" };
        BankLine[] lines = [new(new DateOnly(2026, 11, 3), -18.99m, "ADOBE *CREATIVE CLD 0800 028", "k1"), new(new DateOnly(2026, 11, 4), -9.60m, "COSTA 1234 LEEDS", "k2")];
        var rules = BankMatching.Learn([], lines[0], "Software and subscriptions", "Adobe");
        var made = Cards.FromStatement(lines, card, rules, [], DateTimeOffset.Now);
        Assert.Equal(("Adobe", "ADOBE *CREATIVE CLD 0800 028"), (made[0].Party, made[0].Original));
        Assert.Equal(("COSTA 1234 LEEDS", null), (made[1].Party, made[1].Original)); // no rule: the text is the name, nothing extra kept
    }

    [Fact]
    public void A_bank_statement_line_renamed_at_import_keeps_the_statement_s_text()
    {
        var import = new BankImport(store, new DocumentService(store));
        var now = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);
        var statement = BankStatements.Read("s.csv", "Date,Description,Amount\n2026/11/05,ADOBE SYSTEMS 1234,-18.99\n2026/11/06,COSTA 1234 LEEDS,-9.60\n");
        var first = BankStatements.New(statement.Lines, new HashSet<string>(StringComparer.Ordinal))[0];
        var settings = new BankSettings { Rules = BankMatching.Learn([], first, "Software and subscriptions", "Adobe") };

        var prepared = import.Prepare(statement, settings);
        var adobe = prepared.Single(p => p.Line.Description.StartsWith("ADOBE", StringComparison.Ordinal));
        Assert.Equal("Adobe", adobe.Match.Party);
        foreach (var (line, match) in prepared)
            import.Apply(line, match, match.Category, match.Party, now);

        var entries = store.ListEntries(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        var renamed = entries.Single(e => e.Amount == 18.99m);
        Assert.Equal(("Adobe", "ADOBE SYSTEMS 1234"), (renamed.Party, renamed.Original));
        var plain = entries.Single(e => e.Amount == 9.60m);
        Assert.Equal(("COSTA 1234 LEEDS", null), (plain.Party, plain.Original)); // no name given: the statement's text is the name
    }

    [Fact]
    public void Old_entries_without_the_field_read_and_show_as_before()
    {
        var old = JsonSerializer.Deserialize<MoneyEntry>("""{"id":"x","kind":"expense","date":"2026-11-03","amount":9.6,"party":"COSTA 1234 LEEDS"}""", StoredJson.Options)!;
        Assert.Null(old.Original);
        Assert.Equal("COSTA 1234 LEEDS", old.AsOnStatement);
        Assert.Null(Shops.Raw(old, Named));
        Assert.Equal("COSTA 1234 LEEDS", Shops.Both(old, Named));

        var written = JsonSerializer.Serialize(Spend("a", "Adobe", "ADOBE *CREATIVE CLD"), StoredJson.Options);
        Assert.Contains("\"original\":\"ADOBE *CREATIVE CLD\"", written, StringComparison.Ordinal);
        Assert.DoesNotContain("as_on_statement", written, StringComparison.Ordinal);
        Assert.DoesNotContain("original", JsonSerializer.Serialize(old, StoredJson.Options), StringComparison.Ordinal);

        store.SaveEntry(Spend("kept", "Adobe", "ADOBE *CREATIVE CLD"));
        Assert.Equal("ADOBE *CREATIVE CLD", store.ListEntries(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)).Single(e => e.Id == "kept").Original);
    }

    [Fact]
    public void The_bank_s_text_shown_is_the_original_when_kept()
    {
        var renamed = Spend("a", "Adobe", "ADOBE *CREATIVE CLD");
        Assert.Equal("ADOBE *CREATIVE CLD", Shops.Raw(renamed, Named));
        Assert.Equal("Adobe · ADOBE *CREATIVE CLD", Shops.Both(renamed, Named));
        Assert.True(Shops.Finds("creative", renamed.Party, Named, renamed.Original));

        // A named shop renamed at import: the shop's name over the statement's text.
        var pret = Spend("p", "PRET*A*MANGER LDN", "PRET*A*MANGER 0042 LDN");
        Assert.Equal("Pret A Manger · PRET*A*MANGER 0042 LDN", Shops.Both(pret, Named));
        Assert.Equal("Pret A Manger", Shops.Show(pret.Party, Named));
    }

    [Fact]
    public void The_month_end_sheets_name_the_shop_and_keep_the_statement_s_text()
    {
        var spends = new[]
        {
            Spend("a", "Adobe", "ADOBE *CREATIVE CLD"),
            Spend("p", "PRET*A*MANGER LDN", null, category: "Office"),
            Spend("c", "Costa", null, category: Cards.Personal),
        };
        var sheet = MonthEnd.SpendsSheet(spends, CardList, new Dictionary<string, string>(), Named).Split('\n');
        Assert.Equal("Date,Card,Shop,Original text,Category,Amount,Receipt,Note", sheet[0]);
        Assert.Equal("2026-11-03,Capital on Tap,Adobe,ADOBE *CREATIVE CLD,Software,18.99,Missing,", sheet[1]);
        Assert.Equal("2026-11-03,Capital on Tap,Pret A Manger,PRET*A*MANGER LDN,Office,18.99,Missing,", sheet[2]);
        Assert.Equal("2026-11-03 Pret A Manger 18.99.pdf", MonthEnd.ReceiptName(spends[1], "scan.pdf", Named));
        Assert.Equal("Pret A Manger (PRET*A*MANGER LDN)", MonthEnd.ShopAndOriginal(spends[1], Named));
        Assert.Equal("Adobe (ADOBE *CREATIVE CLD)", MonthEnd.ShopAndOriginal(spends[0], Named));
        Assert.Equal("PRET*A*MANGER LDN", MonthEnd.ShopOf(spends[1])); // without the shops, the stored text

        var personal = Cards.PersonalSheet(CardList, [Spend("x", "Costa", "COSTA 1234 LEEDS", Cards.Personal)], new DateOnly(2026, 11, 30), Named).Split('\n');
        Assert.Equal("2026-11-03,Capital on Tap,Costa,COSTA 1234 LEEDS,,18.99", personal[1]);
    }
}
