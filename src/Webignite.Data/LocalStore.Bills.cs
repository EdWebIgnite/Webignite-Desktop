using Webignite.Core.Finance;

namespace Webignite.Data;

/// <summary>Supplier's bills kept in Webignite (when quotes and invoices are made here instead of Xero).</summary>
public sealed partial class LocalStore
{
    private const string BillContext = "bill:";

    /// <summary>Saves a bill changed on this PC, stamped so the change wins when the PCs sync.</summary>
    public SupplierBill SaveSupplierBill(SupplierBill bill)
    {
        MarkStillHere("bill", bill.Id);
        return Told(Put("supplier_bills", BillContext, bill.Id, bill with { Changed = clock.GetUtcNow() }));
    }

    /// <summary>A bill as it came from the other PC, keeping its time.</summary>
    public SupplierBill PutSupplierBillAsSynced(SupplierBill bill) => Put("supplier_bills", BillContext, bill.Id, bill);

    public SupplierBill? GetSupplierBill(string id) => Find<SupplierBill>("supplier_bills", BillContext, id);

    public void DeleteSupplierBill(string id)
    {
        Remove("supplier_bills", id);
        MarkGone("bill", id);
    }

    public IReadOnlyList<SupplierBill> ListSupplierBills() => ReadAll<SupplierBill>(BillContext, "SELECT id, payload FROM supplier_bills");

    /// <summary>The bill paid and its expense on the money page, saved together so one is never kept without the other.</summary>
    public SupplierBill SavePaidBill(SupplierBill bill, MoneyEntry expense) => InOneGo(() =>
    {
        SaveEntry(expense);
        return SaveSupplierBill(bill);
    });
}
