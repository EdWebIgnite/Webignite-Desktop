using Webignite.Core.Calendar;
using Webignite.Core.Demo;
using Webignite.Core.Documents;
using Webignite.Core.Finance;

namespace Webignite.Tests;

public sealed class DemoDataTests
{
    private static readonly DateOnly Today = new(2026, 11, 25);
    private static readonly DemoSet Demo = DemoData.Build(Today);

    [Fact]
    public void Every_address_is_invented_and_can_reach_nobody()
    {
        var addresses = Demo.Mail.Select(m => m.FromAddress)
            .Concat(Demo.Contacts.SelectMany(c => c.Emails).Select(e => e.Value))
            .Concat(Demo.Clients.Select(c => c.Email!))
            .Concat(Demo.Sent.Select(m => m.ToAddress))
            .ToList();

        Assert.NotEmpty(addresses);
        Assert.All(addresses, a => Assert.EndsWith(".example", a, StringComparison.Ordinal));
    }

    [Fact]
    public void Quotes_and_invoices_come_in_every_state_for_both_companies_in_pounds()
    {
        var papers = Demo.Documents;

        Assert.All(papers, d => Assert.Equal("GBP", d.Document.Currency));
        Assert.Contains(papers, d => Receivables.IsOverdue(d, Today));
        Assert.Contains(papers, d => Receivables.IsOpenQuote(d, Today));
        Assert.Contains(papers, d => d.Settled?.As == Settlement.Paid);
        Assert.Contains(papers, d => d.CreditNotes.Count > 0);
        Assert.Contains(papers, d => d.Status == DocumentStatus.Draft);
        Assert.NotEmpty(Approvals.Waiting(papers));
        Assert.Equal([DemoData.BooksId, DemoData.SalesId], papers.Select(d => d.Document.CompanyId).Distinct().Order());
        // Neither company is VAT registered (no VAT or tax returns in the job), so nothing carries VAT.
        Assert.All(DemoData.Companies.Companies, c => Assert.False(c.VatRegistered));
        Assert.All(papers, d => Assert.Equal(0m, d.Document.TaxTotal));
    }

    [Fact]
    public void The_card_spends_have_receipts_missing_and_one_on_the_wrong_companys_card()
    {
        Assert.InRange(Demo.Spends.Count(s => !s.HasReceipt), 5, 14);
        // Six weeks of spends, and two earlier ones that show Waterstones is usually Alex Mercer Books'.
        Assert.All(Demo.Spends, s => Assert.InRange(Today.DayNumber - s.Entry.Date.DayNumber, 0, 45));
        var books = Assert.Single(Demo.Spends, s => s.Entry.Party == "Waterstones" && Today.DayNumber - s.Entry.Date.DayNumber <= 31);
        Assert.Equal(DemoData.Sales, DemoData.CardOwner(books.Card));
        Assert.Equal(2, Demo.Spends.Count(s => Shops.NameFor(s.Entry.Party, DemoData.ShopSetup) == "Waterstones" && DemoData.CardOwner(s.Card) == DemoData.Books));
        // One of them is in the bank's own spelling, which the shop's spellings tie to Waterstones.
        Assert.Contains(Demo.Spends, s => s.Entry.Party == "WATERSTONES.COM");
        // Every card has spends, and the family card's carry no company.
        Assert.All(DemoData.CardSetup.Cards, c => Assert.Contains(Demo.Spends, s => s.Entry.CardId == c.Id));
        Assert.All(Demo.Spends.Where(s => s.Card == DemoData.FamilyCard), s => Assert.Null(s.Entry.CompanyId));
        Assert.Contains(Demo.Spends, s => s.Entry.Category == Cards.Personal);
    }

    [Fact]
    public void The_spends_renamed_by_the_demo_s_bank_rules_keep_the_card_s_text()
    {
        var renamed = Demo.Spends.Where(s => s.Entry.Original is not null).Select(s => s.Entry).ToList();
        Assert.Equal(["ClickUp", "Uber", "Zoom"], renamed.Select(e => e.Party).Order(StringComparer.Ordinal));
        // Brought in again from their statements, the demo's rules give the same names and keep the same text.
        var card = DemoData.CardSetup.Cards[0];
        foreach (var e in renamed)
        {
            var made = Assert.Single(Cards.FromStatement([new BankLine(e.Date, -e.Amount, e.Original!, e.Id)], card, DemoData.BankSetup.Rules, [], DateTimeOffset.Now));
            Assert.Equal((e.Party, e.Original, e.Category), (made.Party, made.Original, made.Category));
        }
    }

    [Fact]
    public void The_diary_has_a_clash_a_call_with_no_link_a_meeting_with_nobody_and_no_time_to_travel()
    {
        var flags = Diaries.Check(Demo.Events, DemoData.DiarySetup, Today, Today.AddDays(14));
        var kinds = flags.Select(f => f.Kind).ToList();

        Assert.Contains(flags, f => f.Kind == DiaryFlagKind.Clash && f.Date == Today && f.Events.All(e => e.Calendar == "sam"));
        Assert.Contains(DiaryFlagKind.NoJoinLink, kinds);
        Assert.Contains(DiaryFlagKind.NoOneInvited, kinds);
        Assert.Contains(DiaryFlagKind.NoTravelTime, kinds);
        Assert.All(DemoData.Calendars, c => Assert.Contains(Demo.Events, e => e.Calendar == c.Key));
        Assert.DoesNotContain(flags, f => f.Events.Any(e => e.Calendar == "family"));
    }

    [Fact]
    public void Mail_falls_into_every_triage_group_in_both_mailboxes()
    {
        Assert.All(DemoData.MailGroups, g => Assert.Contains(Demo.Mail, m => m.Group == g.Keyword));
        Assert.Equal(Demo.Mail.Count, Demo.Mail.Select(m => m.Id).Distinct().Count());
        Assert.InRange(Demo.Mail.Count + Demo.Sent.Count, 60, 120);
        Assert.Contains(Demo.Mail, m => m.Mailbox == DemoData.BooksMailbox);
        Assert.Contains(Demo.Sent, m => m.Mailbox == DemoData.BooksMailbox);
        // Three weeks of mail, written without em dashes.
        Assert.All(Demo.Mail, m => Assert.InRange((DateTimeOffset.Parse("2026-11-25T08:30:00Z", System.Globalization.CultureInfo.InvariantCulture) - m.Received).TotalDays, 0, 21));
        Assert.All(Demo.Mail.Select(m => m.Body).Concat(Demo.Sent.Select(m => m.Body)), b => Assert.DoesNotContain('\u2014', b));
    }

    [Fact]
    public void The_story_has_four_children_four_trips_and_board_columns()
    {
        Assert.Equal(["Ella's birthday", "Isla's birthday", "Noah's birthday", "Theo's birthday"],
            Demo.Family.Where(f => f.Kind == Webignite.Core.Family.FamilyKind.Birthday).Select(f => f.Title).Order(StringComparer.Ordinal));
        Assert.Equal(4, Demo.Trips.Count);
        Assert.All(Demo.Tasks.Where(t => t.HeadingId is not null), t => Assert.Contains(Demo.Headings, h => h.Id == t.HeadingId && h.ProjectId == t.ProjectId));
        Assert.Contains(Demo.Tasks, t => t.ClickUpId is not null);
        Assert.All(Demo.Files, f => Assert.Contains(Demo.Clients, c => c.Name == f.Folder));
    }

    [Fact]
    public void Ids_are_unique_and_marked_as_demo()
    {
        var ids = Demo.Clients.Select(c => c.Id).Concat(Demo.Contacts.Select(c => c.Id)).Concat(Demo.Documents.Select(d => d.Id))
            .Concat(Demo.Received.Select(e => e.Id)).Concat(Demo.Spends.Select(s => s.Entry.Id)).Concat(Demo.Events.Select(e => e.Id))
            .Concat(Demo.Projects.Select(p => p.Id)).Concat(Demo.Tasks.Select(t => t.Id)).Concat(Demo.Todos.Select(t => t.Id)).Concat(Demo.Renewals.Select(r => r.Id)).Concat(Demo.Headings.Select(h => h.Id))
            .Concat(Demo.Notes.Select(n => n.Id)).Concat(Demo.Retainers.Select(r => r.Id)).Concat(Demo.Recurring.Select(r => r.Id))
            .ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(ids, id => Assert.StartsWith("demo-", id, StringComparison.Ordinal));
    }
}
