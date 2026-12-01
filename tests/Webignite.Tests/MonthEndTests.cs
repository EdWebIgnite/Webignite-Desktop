using Webignite.Core.Alerts;
using Webignite.Core.Finance;
using Webignite.Core.People;

namespace Webignite.Tests;

/// <summary>PA automation 3: the month-end's monthly schedule, file names, what goes in each pack, the copy plan and the accountant's mail.</summary>
public sealed class MonthEndTests
{
    // 1 December 2026 is a Tuesday; 1 August 2026 a Saturday, so its first working day is Monday 3 August.
    private static DateTimeOffset Local(int year, int month, int day, int h, int m = 0)
    {
        var time = new DateTime(year, month, day, h, m, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(time, TimeZoneInfo.Local.GetUtcOffset(time));
    }

    private static readonly MonthEndSettings Monthly = new();
    private static readonly DateOnly November = new(2026, 11, 1);

    private static readonly CardSettings Cards = new()
    {
        Cards =
        [
            new("cot", "Capital on Tap") { CompanyId = "studio", Holder = "Sam Mercer", HolderEmail = "sam@studio.example" },
            new("debit", "Debit card") { CompanyId = "homes", Holder = "Alex Mercer", HolderEmail = "alex@homes.example" },
        ],
    };

    private static MoneyEntry Spend(string id, int month, int day, string party, decimal amount, string card = "cot", string company = "studio", string? category = "Office", bool receipt = true) => new()
    {
        Id = id, Kind = EntryKind.Expense, Date = new DateOnly(2026, month, day), Amount = amount, Party = party, Category = category,
        CardId = card, CompanyId = company, Receipt = receipt ? new EntryReceipt("receipt.pdf", 10) : null,
    };

    [Fact]
    public void It_runs_on_the_first_working_day_at_nine_for_the_month_just_ended()
    {
        Assert.Equal(new DateOnly(2026, 12, 1), MonthEnd.RunDay(Monthly, new DateOnly(2026, 12, 15)));
        Assert.Equal(new DateOnly(2026, 8, 3), MonthEnd.RunDay(Monthly, new DateOnly(2026, 8, 1)));
        Assert.Null(MonthEnd.Covering(Monthly, null, Local(2026, 12, 1, 8, 59)));
        Assert.Equal(November, MonthEnd.Covering(Monthly, null, Local(2026, 12, 1, 9, 0)));
        Assert.Equal(November, MonthEnd.Covering(Monthly, new DateOnly(2026, 10, 1), Local(2026, 12, 1, 9, 30)));
        Assert.Null(MonthEnd.Covering(Monthly, November, Local(2026, 12, 1, 10, 0)));
        Assert.False(MonthEnd.Due(Monthly with { On = false }, null, Local(2026, 12, 1, 10, 0)));
        Assert.Null(MonthEnd.Covering(Monthly, null, Local(2026, 8, 1, 10, 0)));
        Assert.Equal(new DateOnly(2026, 7, 1), MonthEnd.Covering(Monthly, null, Local(2026, 8, 3, 9, 0)));
    }

    [Fact]
    public void A_day_of_the_month_can_be_chosen_and_falls_on_the_last_day_of_a_shorter_month()
    {
        var third = Monthly with { Rule = MonthEndDay.DayOfMonth, DayOfMonth = 3, At = new(14, 30) };
        Assert.Equal(new DateOnly(2026, 12, 3), MonthEnd.RunDay(third, November.AddMonths(1)));
        Assert.Null(MonthEnd.Covering(third, null, Local(2026, 12, 3, 14, 0)));
        Assert.Equal(November, MonthEnd.Covering(third, null, Local(2026, 12, 3, 14, 30)));
        Assert.Equal(new DateOnly(2027, 2, 28), MonthEnd.RunDay(third with { DayOfMonth = 31 }, new DateOnly(2027, 2, 1)));
    }

    [Fact]
    public void Missed_it_catches_up_later_that_month_and_never_runs_twice_for_one_month()
    {
        Assert.Equal(November, MonthEnd.Covering(Monthly, null, Local(2026, 12, 19, 16, 0)));
        Assert.Equal(November, MonthEnd.Covering(Monthly, new DateOnly(2026, 9, 1), Local(2026, 12, 31, 23, 0)));
        Assert.Null(MonthEnd.Covering(Monthly, November, Local(2026, 12, 31, 23, 0)));
        Assert.Equal(new DateOnly(2026, 12, 1), MonthEnd.Covering(Monthly, November, Local(2027, 1, 1, 9, 0)));
        Assert.Equal(Local(2026, 12, 1, 9), MonthEnd.Next(Monthly, Local(2026, 11, 30, 10)));
        Assert.Equal(Local(2027, 1, 1, 9), MonthEnd.Next(Monthly, Local(2026, 12, 1, 9, 30)));
        Assert.Null(MonthEnd.Next(Monthly with { On = false }, Local(2026, 11, 30, 10)));
        Assert.Equal(Local(2027, 1, 1, 9), MonthEnd.Next(Monthly, Local(2026, 11, 30, 10), November));
        Assert.Equal("2026-11", MonthEnd.ShowLast(November));
        Assert.Equal(November, MonthEnd.ReadLast("2026-11"));
        Assert.Null(MonthEnd.ReadLast("November"));
        Assert.Equal(new DateOnly(2026, 10, 1), MonthEnd.LastMonth(new DateOnly(2026, 11, 30)));
    }

    [Fact]
    public void Files_and_folders_are_named_the_invariant_way_and_safe_for_windows()
    {
        Assert.Equal("2026-11 November", MonthEnd.FolderName(November));
        Assert.Equal(Path.Combine("C:", "Studio", "Month-end", "2026-11 November"), MonthEnd.PackFolder(Path.Combine("C:", "Studio"), November));
        Assert.Equal("2026-11-03 Adobe 18.99.pdf", MonthEnd.ReceiptName(new DateOnly(2026, 11, 3), "Adobe", 18.99m, "invoice-123.pdf"));
        Assert.Equal("2026-11-03 Marks Spencer 4.50.jpg", MonthEnd.ReceiptName(new DateOnly(2026, 11, 3), "Marks / Spencer?", 4.5m, "IMG_1.jpg"));
        Assert.Equal("2026-11-03 Spend 4.50", MonthEnd.ReceiptName(new DateOnly(2026, 11, 3), "...", 4.5m, "noextension"));
        Assert.Equal("Capital on Tap Nov.csv", MonthEnd.StatementName("Capital on Tap", "Nov.csv"));
        Assert.Equal(60, MonthEnd.SafeName(new string('a', 80)).Length);
        Assert.Equal("Spends 2026-11.csv", MonthEnd.SheetName(November));
        Assert.Equal("Summary 2026-11.pdf", MonthEnd.SummaryName(November));
    }

    [Fact]
    public void A_pack_takes_the_company_s_card_spends_bills_and_statements_for_the_month()
    {
        var entries = new[]
        {
            Spend("a", 11, 3, "Adobe", 18.99m),
            Spend("b", 11, 30, "LNER", 42.80m, receipt: false),
            Spend("c", 10, 31, "Costa", 3m),
            Spend("d", 12, 1, "Costa", 3m),
            Spend("e", 11, 4, "Screwfix", 129m, card: "debit", company: "homes"),
            Spend("f", 11, 5, "Bank", 5m) with { CardId = null },
            Spend("g", 11, 6, "Refund", 5m) with { Kind = EntryKind.Received },
        };
        Assert.Equal(["a", "b"], MonthEnd.SpendsFor(entries, "studio", November).Select(e => e.Id));
        Assert.Equal(["e"], MonthEnd.SpendsFor(entries, "homes", November).Select(e => e.Id));

        var bills = new[]
        {
            new SupplierBill { Id = "b1", Supplier = "Wexford Print", Date = new DateOnly(2026, 11, 12), Total = 145m, CompanyId = "studio" },
            new SupplierBill { Id = "b2", Supplier = "Skips", Date = new DateOnly(2026, 11, 12), Total = 280m, CompanyId = "homes" },
            new SupplierBill { Id = "b3", Supplier = "Wexford Print", Date = new DateOnly(2026, 10, 12), Total = 90m, CompanyId = "studio" },
        };
        Assert.Equal(["b1"], MonthEnd.BillsFor(bills, "studio", November).Select(b => b.Id));

        var statements = new[]
        {
            new CardStatementFile { Id = "s1", CardId = "cot", FileName = "Oct-Nov.csv", From = new DateOnly(2026, 10, 15), To = new DateOnly(2026, 11, 14) },
            new CardStatementFile { Id = "s2", CardId = "cot", FileName = "Sep.csv", From = new DateOnly(2026, 9, 1), To = new DateOnly(2026, 9, 30) },
            new CardStatementFile { Id = "s3", CardId = "debit", FileName = "Nov.csv", From = new DateOnly(2026, 11, 1), To = new DateOnly(2026, 11, 30) },
        };
        Assert.Equal(["s1"], MonthEnd.StatementsFor(statements, Cards, "studio", November).Select(s => s.Id));
        Assert.Equal(["s3"], MonthEnd.StatementsFor(statements, Cards, "homes", November).Select(s => s.Id));
    }

    [Fact]
    public void Running_again_copies_only_what_is_new_and_two_files_wanting_one_name_both_go_in()
    {
        var items = MonthEnd.Unique(
        [
            new PackItem("Receipts", "2026-11-03 Costa 3.00.pdf", "/r/a.pdf"),
            new PackItem("Receipts", "2026-11-03 Costa 3.00.pdf", "/r/b.pdf"),
            new PackItem("Receipts", "2026-11-03 Costa 3.00.pdf", "/r/c.pdf"),
            new PackItem("Bills", "2026-11-03 Costa 3.00.pdf", "/r/d.pdf"),
        ]);
        Assert.Equal(["2026-11-03 Costa 3.00.pdf", "2026-11-03 Costa 3.00 2.pdf", "2026-11-03 Costa 3.00 3.pdf", "2026-11-03 Costa 3.00.pdf"], items.Select(i => i.Name));

        var first = MonthEnd.PlanCopies(items, []);
        Assert.Equal(4, first.Copy.Count);
        Assert.Empty(first.Skip);

        var again = MonthEnd.PlanCopies(items, ["Receipts/2026-11-03 Costa 3.00.pdf", "receipts\\2026-11-03 costa 3.00 2.pdf", "Bills/2026-11-03 Costa 3.00.pdf"]);
        Assert.Equal(["/r/c.pdf"], again.Copy.Select(i => i.Source));
        Assert.Equal(3, again.Skip.Count);
    }

    [Fact]
    public void The_spends_sheet_and_summary_list_totals_receipts_missing_and_personal_spends()
    {
        var spends = new[]
        {
            Spend("a", 11, 3, "Adobe", 18.99m, category: "Software"),
            Spend("b", 11, 30, "LNER, York", 42.80m, category: "Travel", receipt: false),
            Spend("c", 11, 12, "Boots", 12.50m, category: "Personal", receipt: false),
        };
        var sheet = MonthEnd.SpendsSheet(spends, Cards, new Dictionary<string, string> { ["a"] = "2026-11-03 Adobe 18.99.pdf" });
        Assert.Equal(
            "Date,Card,Shop,Original text,Category,Amount,Receipt,Note\n2026-11-03,Capital on Tap,Adobe,Adobe,Software,18.99,2026-11-03 Adobe 18.99.pdf,\n"
            + "2026-11-30,Capital on Tap,\"LNER, York\",\"LNER, York\",Travel,42.80,Missing,\n2026-11-12,Capital on Tap,Boots,Boots,Personal,12.50,Not needed,\n,,,,Total,74.29,,\n", sheet);
        Assert.Equal("2026-11-03 Adobe 18.99.pdf", MonthEnd.ReceiptName(spends[0], "scan.pdf"));
        Assert.Equal("Adobe", MonthEnd.ShopAndOriginal(spends[0]));

        var (cards, categories) = MonthEnd.Totals(spends, Cards);
        Assert.Equal([new PackTotal("Capital on Tap", 74.29m, 3)], cards);
        Assert.Equal("Travel", categories[0].Name);
        var pack = new MonthPack { Name = "Mercer Studio Ltd", Folder = "/p", Spends = 3, Total = 74.29m, Cards = cards, Categories = categories, Receipts = 1, Missing = 1 };
        var (title, subtitle, sections) = MonthEnd.Summary(pack, November, spends, Cards, [], ["Capital on Tap Nov.csv"], new DateOnly(2026, 12, 1));
        Assert.Equal("Mercer Studio Ltd: month-end for November 2026", title);
        Assert.Equal("3 card spends, R\u00a074.29. 1 receipt in, 1 missing. Made by Webignite on 1 December 2026.", subtitle);
        Assert.Equal(["Totals per card", "Totals per category", "Receipts missing", "Personal spends", "Card statements"], sections.Select(s => s.Heading));
        Assert.Equal(["LNER, York, 30 November, R\u00a042.80"], sections[2].Lines);
        Assert.Equal(["Boots, 12 November, R\u00a012.50", "Total to pay back: R\u00a012.50"], sections[3].Lines);
    }

    [Fact]
    public void The_accountant_s_mail_gives_the_totals_what_is_missing_and_what_is_attached()
    {
        var pack = new MonthPack
        {
            Name = "Mercer Studio Ltd", Folder = "/packs/2026-11 November", Spends = 3, Total = 74.29m, Cards = [new("Capital on Tap", 74.29m, 3)],
            Receipts = 1, Missing = 1, Bills = 1, Statements = 0, Personal = 1, PersonalTotal = 12.50m, Zip = "Receipts and bills 2026-11.zip",
        };
        var missing = new[] { new ReconcileSpend { EntryId = "b", Date = new DateOnly(2026, 11, 30), Party = "LNER", Amount = 42.80m } };
        var (subject, body) = MonthEnd.AccountantMail(pack, November, missing, "Hannah Lowe", "Eddie");
        Assert.Equal("Mercer Studio Ltd: receipts and statements for November 2026", subject);
        Assert.Equal(
            "Hi Hannah,\n\nThe month-end pack for Mercer Studio Ltd for November 2026 is ready.\n\n"
            + "- 3 card spends, R\u00a074.29: Capital on Tap R\u00a074.29\n- 1 receipt in, 1 still missing, which I'm chasing:\n  - LNER, 30 November, R\u00a042.80\n"
            + "- 1 supplier bill and 0 card statements\n- 1 personal spend to be paid back, R\u00a012.50 (on the personal spending sheet)\n\n"
            + "Attached are the summary (PDF), the spends sheet (CSV) and the receipts and bills in one zip file.\n\nThank you,\nEddie", body);

        var big = MonthEnd.AccountantMail(pack with { Zip = null, TooBigToAttach = true, Bytes = 23_400_000 }, November, [], null, "Eddie").Body;
        Assert.StartsWith("Hi there,", big, StringComparison.Ordinal);
        Assert.Contains("none missing", big, StringComparison.Ordinal);
        Assert.Contains("come to 22.3 MB, too big to attach, so they are in the month's folder (/packs/2026-11 November)", big, StringComparison.Ordinal);
        Assert.DoesNotContain("—", big, StringComparison.Ordinal);
    }

    [Fact]
    public void The_card_s_lines_say_what_each_step_did()
    {
        var companies = new CompanySettings { Companies = [new("studio", "Mercer Studio Ltd", "purple") { AccountantEmail = "h@lowe.example" }, new("homes", "Northfield Homes Ltd", "orange")] };
        var result = new MonthEndResult
        {
            Month = November, At = Local(2026, 12, 1, 9), PackMade = true, MissingChecked = true, TidyChecked = true, AccountantReady = true,
            Packs = [new() { CompanyId = "studio", Name = "Mercer Studio Ltd", Folder = "/a", Receipts = 10, Bills = 1 }, new() { CompanyId = "homes", Name = "Northfield Homes Ltd", Folder = "/b", Receipts = 5, Statements = 1 }],
            Spends =
            [
                new() { EntryId = "a", Date = new DateOnly(2026, 11, 3), CardId = "cot", Category = "Office" },
                new() { EntryId = "b", Date = new DateOnly(2026, 11, 4), CardId = "cot", Category = "Office" },
                new() { EntryId = "c", Date = new DateOnly(2026, 11, 5), CardId = "debit", Category = "Other", HasReceipt = true, CompanyId = "studio" },
            ],
            OtherCompany = [new() { EntryId = "c", Date = new DateOnly(2026, 11, 5), From = "studio", ShouldBe = "homes" }],
            CategoriesToChoose = [new() { EntryId = "c", Date = new DateOnly(2026, 11, 5) }],
        };
        Assert.Equal(
        [
            "Packs ready for 2 companies for November: 15 receipts, 1 bill, 1 statement",
            "2 receipts still missing: Sam 2",
            "1 spend looks like the other company's",
            "1 spend needs a category",
            "Mails to 2 accountants are ready to check; no accountant's address for Northfield Homes Ltd",
        ], MonthEndLines.All(result, Cards, companies));
        Assert.Equal("Every receipt for November is in", MonthEndLines.Missing(result with { Spends = [] }, Cards));
        Assert.Empty(MonthEndLines.All(new MonthEndResult(), Cards, companies));
    }
}
