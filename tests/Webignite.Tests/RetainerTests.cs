using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Webignite.Core.Retainers;
using Webignite.Data;

namespace Webignite.Tests;

public sealed class RetainerTests : IDisposable
{
    private static readonly DateOnly Today = Samples.Today; // 31 Oct 2026
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-").FullName;

    private static Retainer Seo(DateOnly starts, int day = 1) => new()
    {
        Id = "r1",
        ClientName = "Fynbos Physio",
        Title = "Monthly SEO",
        DayOfMonth = day,
        Starts = starts,
        Lines = [Samples.Priced("SEO, [Month]", 1, 2800m), Samples.Priced("Hosting", 1, 450m)],
    };

    private static readonly HashSet<string> None = [];

    [Fact]
    public void Invoice_fills_in_the_month_and_totals()
    {
        var invoice = RetainerSchedule.InvoiceFor(Seo(Today), new DateOnly(2026, 11, 1), Samples.Settings);
        Assert.Equal("SEO, November 2026", invoice.Lines[0].Description);
        Assert.Equal("Monthly SEO November 2026", invoice.Reference);
        Assert.Equal(new DateOnly(2026, 11, 1), invoice.Date);
        Assert.Equal(new DateOnly(2026, 11, 8), invoice.DueOrExpiryDate);
        Assert.Equal(3250m, invoice.Total);
        Assert.Empty(DocumentValidator.Validate(invoice));
    }

    [Fact]
    public void Drafts_each_month_from_the_start_up_to_today()
    {
        var due = RetainerSchedule.Due([Seo(new DateOnly(2026, 9, 1))], None, Samples.Settings, Today);
        Assert.Equal(["retainer:r1:2026-09", "retainer:r1:2026-10"], due.Select(d => d.Key));
    }

    [Fact]
    public void Waits_for_its_day_and_skips_drafted_months()
    {
        Assert.Empty(RetainerSchedule.Due([Seo(new DateOnly(2026, 10, 1), day: 31)], None, Samples.Settings, new DateOnly(2026, 10, 30)));
        Assert.Empty(RetainerSchedule.Due([Seo(new DateOnly(2026, 10, 1))], new HashSet<string> { "retainer:r1:2026-10" }, Samples.Settings, Today));
    }

    [Fact]
    public void Next_date_moves_on_once_drafted_and_stops_when_paused()
    {
        Assert.Equal(new DateOnly(2026, 10, 1), RetainerSchedule.NextDate(Seo(new DateOnly(2026, 10, 1)), None, Today));
        Assert.Equal(new DateOnly(2026, 11, 1), RetainerSchedule.NextDate(Seo(new DateOnly(2026, 10, 1)), new HashSet<string> { "retainer:r1:2026-10" }, Today));
        Assert.Null(RetainerSchedule.NextDate(Seo(Today) with { Paused = true }, None, Today));
    }

    [Fact]
    public void Resuming_does_not_draft_the_paused_months()
    {
        var resumed = RetainerSchedule.SetPaused(Seo(new DateOnly(2026, 5, 1)) with { Paused = true }, false, Today);
        Assert.Equal(["retainer:r1:2026-10"], RetainerSchedule.Due([resumed], None, Samples.Settings, Today).Select(d => d.Key));
    }

    private static readonly DateOnly Nov = new(2026, 11, 1), Dec = new(2026, 12, 1);

    [Fact]
    public void Moving_one_invoice_later_leaves_the_other_months_alone()
    {
        // November's goes on 25 November instead of the 1st, and December's still on the 1st.
        var moved = RetainerSchedule.Move(Seo(Nov), Nov, new DateOnly(2026, 11, 25));
        Assert.Equal(new RetainerTurn(Nov, new DateOnly(2026, 11, 25)), RetainerSchedule.Next(moved, None, Today));
        Assert.Empty(RetainerSchedule.Due([moved], None, Samples.Settings, new DateOnly(2026, 11, 24)));
        var invoice = Assert.Single(RetainerSchedule.Due([moved], None, Samples.Settings, new DateOnly(2026, 11, 25))).Invoice;
        Assert.Equal((new DateOnly(2026, 11, 25), "SEO, November 2026"), (invoice.Date, invoice.Lines[0].Description));
        Assert.Equal(Dec, RetainerSchedule.NextDate(moved, new HashSet<string> { "retainer:r1:2026-11" }, new DateOnly(2026, 11, 25)));
        // Null, or its usual day, puts it back.
        Assert.Empty(RetainerSchedule.Move(moved, Nov, null).Moved);
        Assert.Empty(RetainerSchedule.Move(moved, Nov, Nov).Moved);
    }

    [Fact]
    public void An_invoice_moved_into_another_month_is_still_drafted_once_for_its_own_month()
    {
        // The 25 November one goes on 3 December.
        var late = RetainerSchedule.Move(Seo(Nov, day: 25), Nov, new DateOnly(2026, 12, 3));
        Assert.Equal(new RetainerTurn(Nov, new DateOnly(2026, 12, 3)), RetainerSchedule.Next(late, None, new DateOnly(2026, 12, 1)));
        Assert.Equal(["retainer:r1:2026-11"], RetainerSchedule.Due([late], None, Samples.Settings, new DateOnly(2026, 12, 3)).Select(d => d.Key));
        Assert.Equal(new DateOnly(2026, 12, 25), RetainerSchedule.NextDate(late, new HashSet<string> { "retainer:r1:2026-11" }, new DateOnly(2026, 12, 3)));
        // November's on 31 October, a day early.
        var early = RetainerSchedule.Move(Seo(Nov), Nov, Today);
        Assert.Equal(["retainer:r1:2026-11"], RetainerSchedule.Due([early], None, Samples.Settings, Today).Select(d => d.Key));
        Assert.Equal([new RetainerTurn(Nov, Today)], RetainerSchedule.Between(early, new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 30)));
    }

    [Fact]
    public void It_moves_to_any_day_from_today_until_the_one_after_it()
    {
        var retainer = Seo(Nov);
        Assert.True(RetainerSchedule.CanMoveTo(retainer, Nov, Today, Today));
        Assert.False(RetainerSchedule.CanMoveTo(retainer, Nov, Today.AddDays(-1), Today));
        Assert.True(RetainerSchedule.CanMoveTo(retainer, Nov, new DateOnly(2026, 11, 30), Today));
        Assert.False(RetainerSchedule.CanMoveTo(retainer, Nov, Dec, Today));
        Assert.Null(RetainerSchedule.LatestFor(retainer with { Ends = Nov }, Nov));
    }

    [Fact]
    public void A_new_day_of_the_month_takes_a_moved_invoice_along()
    {
        var moved = RetainerSchedule.Move(Seo(Nov), Nov, new DateOnly(2026, 11, 25));
        Assert.Equal(new DateOnly(2026, 11, 15), RetainerSchedule.NextDate(RetainerSchedule.SetDay(moved, 15, Today), None, Today));
        Assert.Equal(new DateOnly(2026, 11, 25), RetainerSchedule.NextDate(RetainerSchedule.SetDay(moved, 1, Today), None, Today));
    }

    [Fact]
    public void Drafting_the_next_one_now_takes_the_place_of_its_own_day()
    {
        using var store = new LocalStore(Path.Combine(folder, "now.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        store.SaveRetainer(Seo(Nov));
        var draft = store.DraftRetainerNow("r1", Nov, Samples.Settings, Today);
        Assert.Equal((Today, "Monthly SEO November 2026"), (draft!.Document.Date, draft.Document.Reference));
        // A second click, and 1 November coming round, make nothing more; December's comes as always.
        Assert.Null(store.DraftRetainerNow("r1", Nov, Samples.Settings, Today));
        Assert.Equal(0, store.DraftRetainerInvoices(Samples.Settings, Nov));
        Assert.Equal(1, store.DraftRetainerInvoices(Samples.Settings, Dec));
        Assert.Equal([Today, Dec], store.List(DocumentKind.Invoice).Select(d => d.Document.Date!.Value).Order());
    }

    [Fact]
    public void Only_the_newest_draft_that_has_not_gone_is_waiting()
    {
        using var store = new LocalStore(Path.Combine(folder, "waiting.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        var retainer = store.SaveRetainer(Seo(new DateOnly(2026, 9, 1)));
        Assert.Null(RetainerSchedule.Waiting(retainer, store.DraftsMade(), store.Get));
        store.DraftRetainerInvoices(Samples.Settings, Today);
        var waiting = RetainerSchedule.Waiting(retainer, store.DraftsMade(), store.Get);
        Assert.Equal(new DateOnly(2026, 10, 1), waiting!.Value.Month);
        store.Save(waiting.Value.Draft with { Delivery = new Delivery { Emailed = DateTimeOffset.UnixEpoch } });
        Assert.Null(RetainerSchedule.Waiting(retainer, store.DraftsMade(), store.Get));
    }

    [Fact]
    public void Check_wants_a_client_and_priced_lines()
    {
        Assert.Empty(RetainerSchedule.Check(Seo(Today)));
        var empty = Seo(Today) with { ClientName = " ", Lines = [] };
        Assert.Equal(["Choose the client.", "Add at least one line."], RetainerSchedule.Check(empty));
        Assert.Contains("Every line needs a quantity and a price.",
            RetainerSchedule.Check(Seo(Today) with { Lines = [new Line { Description = "SEO", UnitPrice = 100m }] }));
    }

    [Fact]
    public void Store_drafts_once_and_not_again_after_a_draft_is_removed()
    {
        using var store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        store.SaveRetainer(Seo(new DateOnly(2026, 10, 1)));
        Assert.Equal(1, store.DraftRetainerInvoices(Samples.Settings, Today));
        Assert.Equal(0, store.DraftRetainerInvoices(Samples.Settings, Today));

        var draft = Assert.Single(store.List(DocumentKind.Invoice));
        Assert.Equal(DocumentStatus.Draft, draft.Status);
        Assert.Equal("Fynbos Physio", draft.Document.Customer.Name);
        Assert.Equal(draft.Id, store.DraftsMade()["retainer:r1:2026-10"]);

        store.DeleteRetainer("r1");
        Assert.Empty(store.ListRetainers());
        Assert.Single(store.List(DocumentKind.Invoice));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }
}
