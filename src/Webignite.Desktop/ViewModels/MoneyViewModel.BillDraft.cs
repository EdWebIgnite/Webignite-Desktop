using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Xero;
using Webignite.Xero;

namespace Webignite.Desktop.ViewModels;

/// <summary>Drafting a supplier's bill in Xero from their PDF: read, checked here, then sent as a draft.</summary>
public partial class MoneyViewModel
{
    private byte[]? billPdf;
    private string? billPdfName;

    public ObservableCollection<XeroSalesAccount> ExpenseAccounts { get; } = [];

    [ObservableProperty] public partial bool DraftingBill { get; set; }
    [ObservableProperty] public partial bool BillBusy { get; set; }
    [ObservableProperty] public partial string BillSupplier { get; set; } = "";
    [ObservableProperty] public partial string BillNumber { get; set; } = "";
    [ObservableProperty] public partial DateTime? BillDate { get; set; }
    [ObservableProperty] public partial DateTime? BillDue { get; set; }
    [ObservableProperty] public partial string BillTotal { get; set; } = "";
    [ObservableProperty] public partial string BillDescription { get; set; } = "";
    [ObservableProperty] public partial XeroSalesAccount? BillAccount { get; set; }

    /// <summary>What the bill was for, when it is kept in Webignite; it says which expense account the books use.</summary>
    [ObservableProperty] public partial string BillCategory { get; set; } = ExpenseCategories.All[0];

    /// <summary>Starts a bill typed in by hand, with no PDF, to keep in Webignite.</summary>
    [RelayCommand]
    private void StartBillByHand()
    {
        billRun++;
        BillBusy = false;
        billPdf = null;
        billPdfName = null;
        OnPropertyChanged(nameof(BillFileName));
        EmptyBill();
        DraftingBill = true;
    }

    // Counts the bills started and put away, so what is still being read or sent for one before doesn't touch the boxes now.
    private int billRun;

    // Nothing of the bill before stays in the boxes, or it could go out with this one.
    private void EmptyBill()
    {
        BillSupplier = BillNumber = BillTotal = BillDescription = "";
        BillDate = DateTime.Today;
        BillDue = null;
        BillAccount = null;
        BillCategory = ExpenseCategories.All[0];
        AskAddSupplier = false;
        SayBill("", problem: false);
    }

    // Whose accounts are listed: each company's Xero has its own.
    private string? accountsFor;
    [ObservableProperty] public partial string BillMessage { get; set; } = "";
    [ObservableProperty] public partial bool BillMessageIsProblem { get; set; }
    [ObservableProperty] public partial bool AskAddSupplier { get; set; }

    public string BillFileName => billPdfName ?? "";

    /// <summary>Reads the supplier's PDF into the boxes. Called by the page once a PDF was picked.</summary>
    public async Task StartBillAsync(string path)
    {
        var run = ++billRun;
        EmptyBill();
        billPdf = null;
        billPdfName = Path.GetFileName(path);
        OnPropertyChanged(nameof(BillFileName));
        DraftingBill = true;
        BillBusy = true;
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            if (run != billRun)
                return;
            billPdf = bytes;
            var text = "";
            try
            {
                text = await Task.Run(() => Webignite.Tools.PdfText.Read(bytes, maxPages: 3));
            }
            catch (InvalidDataException)
            {
                // Not readable as a PDF: the boxes stay empty to fill in.
            }
            IReadOnlyList<string> suppliers = [];
            var company = Companies.CompanyId;
            if (services.XeroApiFor(company) is { } api && !OwnBills)
            {
                suppliers = [.. (await api.ContactsAsync()).Where(c => c.Active).Select(c => c.Name)];
                if (ExpenseAccounts.Count == 0 || accountsFor != company)
                {
                    // Emptied first, so the other company's aren't offered when Xero can't be reached.
                    ExpenseAccounts.Clear();
                    var accounts = await api.ExpenseAccountsAsync();
                    if (run != billRun)
                        return;
                    foreach (var account in accounts)
                        ExpenseAccounts.Add(account);
                    accountsFor = company;
                }
                if (run != billRun)
                    return;
                BillAccount = ExpenseAccounts.FirstOrDefault(a => a.Code == services.Settings.Xero.BillAccountCode);
            }
            if (run != billRun)
                return;
            var read = BillReader.Read(text, suppliers);
            BillSupplier = read.Supplier;
            BillNumber = read.Number ?? "";
            BillDate = read.Date?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today;
            BillDue = read.Due?.ToDateTime(TimeOnly.MinValue);
            BillTotal = read.Total?.ToString("0.00", CultureInfo.CurrentCulture) ?? "";
            BillDescription = read.Description;
            if (text.Trim().Length == 0)
                SayBill("Couldn't read any words in this PDF (it may be a scan). Fill in the details.", problem: true);
            else
                SayBill(OwnBills ? "Read from the PDF. Check each box, then keep it." : "Read from the PDF. Check each box before it goes to Xero.", problem: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or XeroException or HttpRequestException or TaskCanceledException)
        {
            if (run == billRun)
                SayBill("Couldn't get it ready: " + e.Message, problem: true);
        }
        finally
        {
            if (run == billRun)
                BillBusy = false;
        }
    }

    [RelayCommand]
    private void CancelBill()
    {
        billRun++;
        BillBusy = false;
        DraftingBill = false;
        billPdf = null;
        billPdfName = null;
    }

    [RelayCommand]
    private Task DraftBill() => SendBill(addSupplier: false);

    [RelayCommand]
    private Task AddSupplierAndDraft() => SendBill(addSupplier: true);

    private async Task SendBill(bool addSupplier)
    {
        var bill = new BillDraft
        {
            Supplier = BillSupplier.Trim(),
            Number = string.IsNullOrWhiteSpace(BillNumber) ? null : BillNumber.Trim(),
            Date = BillDate is { } d ? DateOnly.FromDateTime(d) : null,
            Due = BillDue is { } due ? DateOnly.FromDateTime(due) : null,
            Total = Money.Parse(BillTotal),
            Description = BillDescription.Trim(),
        };
        if (BillReader.Check(bill) is { } problem)
        {
            SayBill(problem, problem: true);
            return;
        }
        if (OwnBills)
        {
            KeepOwnBill(bill);
            return;
        }
        if (BillAccount is not { } account)
        {
            SayBill("Pick the expense account it goes to.", problem: true);
            return;
        }
        if (services.XeroApiFor(Companies.CompanyId) is not { } api)
        {
            SayBill("Connect Xero in Settings first.", problem: true);
            return;
        }
        services.Settings.Xero = services.Settings.Xero with { BillAccountCode = account.Code };
        var run = billRun;
        BillBusy = true;
        AskAddSupplier = false;
        SayBill("Talking to Xero…", problem: false);
        try
        {
            var result = await services.Work.Run("Drafting a bill in Xero", () => new XeroBillDrafts(api).DraftAsync(bill, account.Code, billPdf, billPdfName, addSupplier));
            switch (result)
            {
                case XeroBillDrafts.Result.NeedsSupplier when run != billRun:
                    break; // cancelled meanwhile
                case XeroBillDrafts.Result.NeedsSupplier needs:
                    AskAddSupplier = needs.Question.Contains("Add them", StringComparison.Ordinal);
                    SayBill(needs.Question, problem: true);
                    break;
                case XeroBillDrafts.Result.Done done:
                    if (run == billRun)
                    {
                        DraftingBill = false;
                        billPdf = null;
                    }
                    await services.XeroBills.RunAsync();
                    RefreshBills();
                    BillsRead = done.Problem ?? $"Bill from {bill.Supplier} for {Money.Show(bill.Total!.Value)} is a draft in Xero. Approve it there.";
                    break;
            }
        }
        catch (Exception e) when (e is XeroException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            if (run == billRun)
                SayBill("Couldn't draft it in Xero: " + e.Message, problem: true);
        }
        finally
        {
            if (run == billRun)
                BillBusy = false;
        }
    }

    // Kept in Webignite: owed until it is marked paid, with the supplier's PDF kept as its file.
    private void KeepOwnBill(BillDraft draft)
    {
        var bill = new SupplierBill
        {
            Id = SupplierBill.NewId(), Supplier = draft.Supplier, Number = draft.Number, Date = draft.Date!.Value, Due = draft.Due,
            Total = draft.Total!.Value, Category = BillCategory, Description = draft.Description, CompanyId = BankCompany, Created = DateTimeOffset.UtcNow,
        };
        if (SupplierBills.Check(bill) is { } problem)
        {
            SayBill(problem, problem: true);
            return;
        }
        try
        {
            if (billPdf is { } pdf && billPdfName is { } name)
                bill = bill with { Receipt = services.Receipts.Keep(bill.Id, name, pdf) };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Webignite.Data.AppLog.Write("Keeping a bill's PDF", e);
            SayBill("Couldn't keep the PDF: " + e.Message, problem: true);
            return;
        }
        services.Store.SaveSupplierBill(bill);
        DraftingBill = false;
        billPdf = null;
        billPdfName = null;
        RefreshOwnBills();
        BillsRead = $"Bill from {bill.Supplier} for {Money.Show(bill.Total, BillCurrency(bill))} kept. Mark it paid when you've paid it.";
    }

    private void SayBill(string text, bool problem)
    {
        BillMessage = text;
        BillMessageIsProblem = problem;
    }
}
