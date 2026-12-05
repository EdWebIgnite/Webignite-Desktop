using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Webignite.Core.Documents;
using Webignite.Core.People;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// How one company bills, under its row in Settings, People and companies: its Xero organisation, currency, VAT,
/// numbering and sending mailbox. Made when Billing is opened. Each change saves as it is made; anything left on
/// "as in Settings" uses the app-wide setting.
/// </summary>
public sealed partial class CompanyBillingEdit : ObservableObject
{
    private readonly AppServices services;
    private readonly Action<Func<Company, Company>> keep;
    private readonly bool loading;

    public CompanyBillingEdit(Company company, AppServices services, Action<Func<Company, Company>> keep)
    {
        this.services = services;
        this.keep = keep;
        loading = true;
        Currencies = [new Choice<string?>("As in Settings", null), .. Webignite.Core.Documents.Currencies.All.Select(c => new Choice<string?>(c.Name, c.Code))];
        Currency = Currencies.FirstOrDefault(c => c.Value == company.Currency) ?? Currencies[0];
        Mailboxes = [new Choice<string?>("The invoices mailbox", null), .. services.Store.ListMailAccounts().Select(a => new Choice<string?>(a.Address, a.Id))];
        Mailbox = Mailboxes.FirstOrDefault(m => m.Value == company.MailboxId) ?? Mailboxes[0];
        var connected = new Choice<string?>("The one connected in Settings", null);
        Organisations = company.XeroTenantId is { } id ? [connected, new Choice<string?>(company.XeroTenantName ?? id, id)] : [connected];
        Organisation = Organisations.FirstOrDefault(o => o.Value == company.XeroTenantId) ?? connected;
        VatRegistered = company.VatRegistered;
        VatFrom = company.VatFrom?.ToDateTime(TimeOnly.MinValue);
        VatRateText = company.VatRate.ToString("0.##", CultureInfo.CurrentCulture);
        VatNumber = company.VatNumber ?? "";
        XeroTaxType = company.XeroTaxType;
        QuotePrefix = company.QuotePrefix ?? "";
        InvoicePrefix = company.InvoicePrefix ?? "";
        AccountantName = company.AccountantName ?? "";
        AccountantEmail = company.AccountantEmail ?? "";
        Folder = company.Folder ?? "";
        FolderHint = services.MonthEnd.CompanyFolder(company with { Folder = null }, company.Name);
        loading = false;
        if (services.UsesXero && services.Xero is { HasSavedSignIn: true } && !services.IsDemo)
            ReadOrganisations(company).Forget("Reading the Xero organisations");
    }

    /// <summary>Whether Xero is used: off, its organisation and tax type are hidden.</summary>
    public bool UsesXero => services.UsesXero;

    public IReadOnlyList<Choice<string?>> Currencies { get; }
    public IReadOnlyList<Choice<string?>> Mailboxes { get; }

    [ObservableProperty] public partial IReadOnlyList<Choice<string?>> Organisations { get; private set; }
    [ObservableProperty] public partial Choice<string?> Organisation { get; set; }
    [ObservableProperty] public partial Choice<string?> Currency { get; set; }
    [ObservableProperty] public partial Choice<string?> Mailbox { get; set; }
    [ObservableProperty] public partial bool VatRegistered { get; set; }
    [ObservableProperty] public partial DateTime? VatFrom { get; set; }
    [ObservableProperty] public partial string VatRateText { get; set; }
    [ObservableProperty] public partial string VatNumber { get; set; }
    [ObservableProperty] public partial string XeroTaxType { get; set; }
    [ObservableProperty] public partial string QuotePrefix { get; set; }
    [ObservableProperty] public partial string InvoicePrefix { get; set; }
    [ObservableProperty] public partial string AccountantName { get; set; }
    [ObservableProperty] public partial string AccountantEmail { get; set; }
    [ObservableProperty] public partial string Folder { get; set; }

    /// <summary>Where its packs go when no folder is typed.</summary>
    public string FolderHint { get; }

    [ObservableProperty] public partial string Message { get; set; } = "";

    // Every organisation the Xero sign-in reaches, so each company can go to its own.
    private async Task ReadOrganisations(Company company)
    {
        try
        {
            var tenants = await services.Xero!.TenantsAsync(CancellationToken.None);
            var list = new List<Choice<string?>> { Organisations[0] };
            list.AddRange(tenants.Select(t => new Choice<string?>(t.TenantName, t.TenantId)));
            if (company.XeroTenantId is { } id && list.All(o => o.Value != id))
                list.Add(new Choice<string?>(company.XeroTenantName ?? id, id));
            var picked = Organisation?.Value;
            Organisations = list;
            Organisation = list.FirstOrDefault(o => o.Value == picked) ?? list[0];
        }
        catch (HttpRequestException)
        {
            Message = "Xero couldn't be reached to list the organisations. Try again later.";
        }
    }

    partial void OnOrganisationChanged(Choice<string?> value)
    {
        // Filling the list again picks the same one, which is not a change.
        if (!loading && value is not null)
            Keep(c => c.XeroTenantId == value.Value ? c : c with { XeroTenantId = value.Value, XeroTenantName = value.Value is null ? null : value.Label });
    }

    partial void OnCurrencyChanged(Choice<string?> value) => Keep(c => c with { Currency = value?.Value });
    partial void OnMailboxChanged(Choice<string?> value) => Keep(c => c with { MailboxId = value?.Value });
    partial void OnVatRegisteredChanged(bool value) => Keep(c => c with { VatRegistered = value });
    partial void OnVatFromChanged(DateTime? value) => Keep(c => c with { VatFrom = value is { } day ? DateOnly.FromDateTime(day) : null });
    partial void OnVatNumberChanged(string value) => Keep(c => c with { VatNumber = Blank(value) });
    partial void OnXeroTaxTypeChanged(string value) => Keep(c => c with { XeroTaxType = Blank(value)?.ToUpperInvariant() ?? "OUTPUT2" });
    partial void OnQuotePrefixChanged(string value) => Keep(c => c with { QuotePrefix = Blank(value) });
    partial void OnInvoicePrefixChanged(string value) => Keep(c => c with { InvoicePrefix = Blank(value) });
    partial void OnAccountantNameChanged(string value) => Keep(c => c with { AccountantName = Blank(value) });
    partial void OnAccountantEmailChanged(string value) => Keep(c => c with { AccountantEmail = Blank(value) });
    partial void OnFolderChanged(string value) => Keep(c => c with { Folder = Blank(value) });

    partial void OnVatRateTextChanged(string value)
    {
        if (loading)
            return;
        if (decimal.TryParse(value.Trim().TrimEnd('%'), NumberStyles.Number, CultureInfo.CurrentCulture, out var rate) && rate is > 0 and <= 100)
        {
            Message = "";
            Keep(c => c with { VatRate = rate });
        }
        else
            Message = "Type the VAT rate as a number, e.g. 15.";
    }

    private void Keep(Func<Company, Company> change)
    {
        if (!loading)
            keep(change);
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
