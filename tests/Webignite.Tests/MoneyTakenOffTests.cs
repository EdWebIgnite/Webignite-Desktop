using Webignite.Core.Clients;
using Webignite.Core.Finance;
using Webignite.Core.Sync;
using Webignite.Core.Tasks;

namespace Webignite.Tests;

/// <summary>
/// A payment recorded by mistake comes off the invoice again, on both PCs; a bill whose expense goes is owed again; a
/// draft given to another customer leaves the first one's address behind; and to-dos whose reason has gone tick off.
/// </summary>
public sealed class MoneyTakenOffTests
{
    private static readonly DateOnly Day = new(2026, 9, 1);
    private static DateTimeOffset At(int days) => new(Day.AddDays(days).ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(2));

    private static StoredDocument Issued(decimal price = 1000m) =>
        OwnInvoicing.Issue(Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Website care", 1, price)) with
            { Currency = "ZAR", Date = Day, Customer = new Customer { Name = "Karoo Coffee" } })), [], At(0))!;

    [Fact]
    public void Taking_the_payment_off_opens_the_invoice_again()
    {
        var paid = OwnInvoicing.Record(Issued(), 1000m, Day.AddDays(3), "EFT", At(3))!;
        Assert.Equal((Settlement.Paid, Day.AddDays(3)), (paid.Settled!.As, paid.Xero.PaidOn));

        var open = OwnInvoicing.TakeOff(paid, paid.Own!.Payments.Single())!;
        Assert.Null(open.Settled);
        Assert.Null(open.Xero.PaidOn); // or it would still count as paid that month
        Assert.Equal(1000m, OwnInvoicing.Due(open));
        Assert.True(OwnInvoicing.CanRecord(open));
        Assert.Null(OwnInvoicing.TakeOff(open, paid.Own.Payments.Single())); // off already

        var back = OwnInvoicing.PutBack(open, paid.Own.Payments.Single(), At(4))!;
        Assert.Equal((Settlement.Paid, Day.AddDays(3)), (back.Settled!.As, back.Xero.PaidOn));
    }

    [Fact]
    public void The_other_pc_doesnt_bring_it_back_and_undo_survives_too()
    {
        var paid = OwnInvoicing.Record(Issued(), 400m, Day.AddDays(3), null, At(3))! with { Updated = At(3) };
        var payment = paid.Own!.Payments.Single();
        var off = OwnInvoicing.TakeOff(paid, payment)! with { Updated = At(4) };

        // The other PC still has the payment, and changed something else later.
        var there = paid with { Updated = At(5) };
        Assert.Equal(1000m, OwnInvoicing.Due(SharedMerge.Document(off, there)));

        var undone = OwnInvoicing.PutBack(off, payment, At(6))! with { Updated = At(6) };
        Assert.Equal(600m, OwnInvoicing.Due(SharedMerge.Document(off, undone)));
        Assert.Equal(600m, OwnInvoicing.Due(SharedMerge.Document(there, undone)));
    }

    [Fact]
    public void Of_two_alike_only_the_one_the_line_stands_for_goes()
    {
        var twice = OwnInvoicing.Record(OwnInvoicing.Record(Issued(), 300m, Day.AddDays(3), "first", At(3))!, 300m, Day.AddDays(3), "second", At(9))!;
        var line = new MoneyEntry { Id = "m", Kind = EntryKind.Received, Date = Day.AddDays(3), Amount = 300m, DocumentId = twice.Id, Created = At(9).AddSeconds(1) };
        Assert.Equal("second", OwnInvoicing.PaymentFor(twice, line)!.Note);
        Assert.Null(OwnInvoicing.PaymentFor(twice, line with { Amount = 299m }));
    }

    [Fact]
    public void A_bill_is_owed_again_when_the_expense_that_paid_it_goes()
    {
        var bill = new SupplierBill { Id = "b", Supplier = "xneelo", Date = Day, Total = 899m, Created = At(0) };
        var (paid, expense) = SupplierBills.Pay(bill, Day.AddDays(2), At(2))!.Value;
        Assert.True(SupplierBills.IsOwed(SupplierBills.Unpay(paid, expense)!));
        Assert.Null(SupplierBills.Unpay(paid, expense with { Id = "another", BillId = "b" }));
        Assert.Null(SupplierBills.Unpay(bill, expense));
    }

    [Fact]
    public void Another_customer_doesnt_get_the_first_ones_address()
    {
        var given = new Customer { Name = "Karoo Coffee", Email = "accounts@karoo.example", Phone = "021", AddressLines = ["1 Long Street"], City = "Cape Town" };
        var other = given.Named("Bosveld Builders", new Client { Id = "c", Name = "Bosveld Builders" });
        Assert.Equal(("Bosveld Builders", null, null, null), (other.Name, other.Email, other.Phone, other.City));
        Assert.Empty(other.AddressLines);

        // The same customer typed another way, or their name put right, keeps it.
        Assert.Equal("Cape Town", given.Named("karoo  coffee ", null).City);
        var client = new Client { Id = "k", Name = "Karoo Coffee Roasters", Email = "Accounts@Karoo.example; info@karoo.example" };
        Assert.Equal("Cape Town", given.Named("Karoo Coffee Roasters", client).City);
    }

    [Fact]
    public void Chases_and_finish_the_draft_tick_off_once_their_reason_has_gone()
    {
        TaskItem Task(string id, string key, string document) => new() { Id = id, Title = id, AutoKey = key, DocumentId = document, Created = At(0) };
        var open = Issued();
        var paid = OwnInvoicing.Record(Issued(), 1000m, Day.AddDays(3), null, At(3))! with { Id = "paid" };
        var draft = Samples.Stored() with { Id = "draft" };
        TaskItem[] tasks =
        [
            Task("still owed", $"{AutomaticTasks.ReminderKey}{open.Id}:0", open.Id),
            Task("paid", $"{AutomaticTasks.ReminderKey}paid:0", "paid"),
            Task("deleted", $"{AutomaticTasks.FollowUpKey}gone", "gone"),
            Task("still a draft", $"{AutomaticTasks.StaleDraftKey}draft", "draft"),
            Task("finished", $"{AutomaticTasks.StaleDraftKey}{open.Id}", open.Id),
            Task("typed by hand", "", "paid") with { AutoKey = null },
        ];
        Assert.Equal(["paid", "deleted", "finished"], AutomaticTasks.Over(tasks, [open, paid, draft]).Select(t => t.Id));
    }
}
