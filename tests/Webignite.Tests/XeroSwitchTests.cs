using Webignite.Core.Documents;
using Webignite.Core.Sync;
using Webignite.Core.Xero;

namespace Webignite.Tests;

/// <summary>The Use Xero switch, and what Ignis takes over from Xero when it is switched off.</summary>
public sealed class XeroSwitchTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 9, 8, 0, 0, TimeSpan.Zero);
    private static readonly int[] Counts = [0, 1, 3];

    [Fact]
    public void Never_chosen_it_follows_whether_xero_was_set_up_and_a_choice_stands()
    {
        Assert.True(XeroSwitch.IsOn(null, setUp: true));
        Assert.False(XeroSwitch.IsOn(null, setUp: false));
        Assert.False(XeroSwitch.IsOn(false, setUp: true));
        Assert.True(XeroSwitch.IsOn(true, setUp: false));
    }

    [Fact]
    public void An_approved_invoice_is_made_final_here_with_xeros_number_and_what_was_paid_there()
    {
        var open = Samples.InXero("0107", total: 1000m)
            .WithXero(x => x with { Status = XeroStatuses.Authorised, AmountDue = 400m, AmountPaid = 600m, Checked = Now.AddDays(-1) })
            .WithDelivery(d => d with { Approved = Now.AddDays(-20), Emailed = Now.AddDays(-20) });

        var taken = XeroSwitch.TakeOver(open, Now)!;

        Assert.Equal(DocumentStatus.Issued, taken.Status);
        Assert.Equal("INV-0107", taken.Own!.Number);
        Assert.Equal("INV-0107", OwnInvoicing.NumberOf(taken));
        Assert.Equal(open.Delivery.Approved, taken.Own.Issued);
        Assert.Null(taken.Xero.Id);
        Assert.Equal("x-0107", taken.FromXero!.Id);
        var paid = Assert.Single(taken.Own.Payments);
        Assert.Equal(600m, paid.Amount);
        Assert.Equal(XeroSwitch.PaidInXero, paid.Note);
        Assert.Equal(400m, OwnInvoicing.Due(taken));
        Assert.Null(taken.Settled);
        // From now on it is paid off, chased, voided or credited here.
        Assert.True(OwnInvoicing.CanRecord(taken));
        Assert.True(OwnInvoicing.CanCredit(taken));
        Assert.False(OwnInvoicing.CanVoid(taken)); // something was paid
        Assert.Equal(open.Delivery, taken.Delivery);
    }

    [Fact]
    public void Nothing_paid_yet_it_owes_the_whole_total_and_can_be_voided()
    {
        var open = Samples.InXero("0108", total: 750m).WithXero(x => x with { Status = XeroStatuses.Authorised, AmountDue = 750m });

        var taken = XeroSwitch.TakeOver(open, Now)!;

        Assert.Empty(taken.Own!.Payments);
        Assert.Equal(750m, OwnInvoicing.Due(taken));
        Assert.True(OwnInvoicing.CanVoid(taken));
    }

    [Fact]
    public void A_sent_quote_waits_for_the_clients_answer_here()
    {
        var quote = Samples.InXero("0042", kind: DocumentKind.Quote).WithXero(x => x with { Status = XeroStatuses.Sent });

        var taken = XeroSwitch.TakeOver(quote, Now)!;

        Assert.Equal(DocumentStatus.Issued, taken.Status);
        Assert.Equal("QU-0042", taken.Own!.Number);
        Assert.True(OwnInvoicing.CanDecide(taken));
    }

    [Fact]
    public void A_draft_in_xero_becomes_a_draft_here_that_keeps_its_number()
    {
        var draft = Samples.InXero("0109").WithXero(x => x with { Status = XeroStatuses.Draft, State = XeroWriteState.Verified });
        var all = new[] { Samples.InXero("0200") with { Status = DocumentStatus.Issued, Own = new OwnIssue { Number = "INV-0200" }, Xero = new() } };

        var taken = XeroSwitch.TakeOver(draft, Now)!;

        Assert.Equal(DocumentStatus.Draft, taken.Status);
        Assert.Null(taken.Own);
        Assert.Equal(XeroWriteState.None, taken.Xero.State);
        Assert.Equal(DocumentOrigin.New, taken.Document.Origin);
        Assert.True(OwnInvoicing.CanIssue(taken));
        Assert.Equal("INV-0109", OwnInvoicing.Issue(taken, all, Now)!.Own!.Number);
    }

    [Fact]
    public void A_write_to_xero_that_never_came_back_becomes_a_plain_draft()
    {
        var stuck = Samples.Stored() with { Status = DocumentStatus.InXero, Xero = new XeroLink { State = XeroWriteState.Uncertain, Problems = ["Timed out"] } };

        var taken = XeroSwitch.TakeOver(stuck, Now)!;

        Assert.Equal(DocumentStatus.Draft, taken.Status);
        Assert.Null(taken.FromXero);
        Assert.Empty(taken.Xero.Problems);
        Assert.True(OwnInvoicing.CanIssue(taken));
    }

    [Fact]
    public void Paid_voided_or_answered_ones_and_ignis_own_stay_as_they_are()
    {
        var paid = Samples.InXero("1") with { Settled = new SettledState { On = Now, As = Settlement.Paid } };
        var own = Samples.Stored() with { Status = DocumentStatus.Issued, Own = new OwnIssue { Number = "INV-0001" } };
        var draft = Samples.Stored();

        Assert.Null(XeroSwitch.TakeOver(paid, Now));
        Assert.Null(XeroSwitch.TakeOver(own, Now));
        Assert.Null(XeroSwitch.TakeOver(draft, Now));
        Assert.Equal(0, XeroSwitch.ToTakeOver([paid, own, draft]));
        Assert.Equal(1, XeroSwitch.ToTakeOver([paid, Samples.InXero("2")]));
    }

    [Fact]
    public void The_question_says_how_many_are_taken_over_and_that_nothing_is_deleted()
    {
        Assert.DoesNotContain("taken over", XeroSwitch.OffQuestion(0));
        Assert.Contains("The one quote or invoice", XeroSwitch.OffQuestion(1));
        Assert.Contains("The 3 quotes and invoices", XeroSwitch.OffQuestion(3));
        foreach (var n in Counts)
        {
            Assert.Contains("Nothing in Xero or here is deleted.", XeroSwitch.OffQuestion(n));
            Assert.DoesNotContain('—', XeroSwitch.OffQuestion(n));
        }
    }

    [Fact]
    public void Taken_over_on_one_pc_the_other_pcs_old_xero_link_does_not_come_back()
    {
        var before = Samples.InXero("0107").WithXero(x => x with { Status = XeroStatuses.Authorised, AmountDue = 450m }) with { Updated = Now };
        var taken = XeroSwitch.TakeOver(before, Now)! with { Updated = Now.AddMinutes(1) };
        // The other PC read Xero after this one took it over, so its copy is newer but still tied to Xero.
        var other = before.WithXero(x => x with { Checked = Now.AddMinutes(2) }) with { Updated = Now.AddMinutes(2) };

        foreach (var merged in new[] { SharedMerge.Document(taken, other), SharedMerge.Document(other, taken) })
        {
            Assert.Null(merged.Xero.Id);
            Assert.Equal("x-0107", merged.FromXero!.Id);
            Assert.Equal(DocumentStatus.Issued, merged.Status);
            Assert.Equal("INV-0107", merged.Own!.Number);
        }
    }

    [Fact]
    public void What_xero_says_about_payments_no_longer_counts_once_taken_over()
    {
        var taken = XeroSwitch.TakeOver(Samples.InXero("0107").WithXero(x => x with { Status = XeroStatuses.Authorised, AmountDue = 450m }), Now)!;

        var (changed, news) = Receivables.Apply(taken, new XeroStanding(XeroStatuses.Paid, 0m, 450m, Samples.Today), Now);

        Assert.Null(changed);
        Assert.Null(news);
    }
}
