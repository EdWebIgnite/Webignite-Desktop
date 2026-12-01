using CommunityToolkit.Mvvm.ComponentModel;
using Webignite.Core.Documents;
using Webignite.Core.People;

namespace Webignite.Desktop.ViewModels;

// Which company a quote or invoice is from. The company sets its currency and VAT, its numbering, the Xero
// organisation it goes to, its branding and the mailbox it is sent from (CompanyBilling).
public partial class DocumentEditorViewModel
{
    private CompanySettings? companies; // read once: Build runs on every key

    private CompanySettings Companies => companies ??= services.Settings.Companies;

    /// <summary>The companies a document can be from, shown only when some are set up.</summary>
    public IReadOnlyList<Choice<Company>> CompanyChoices => [.. Companies.Companies.Select(c => new Choice<Company>(c.Name, c))];

    public bool HasCompanies => Companies.Companies.Count > 0;

    /// <summary>The company it is from; a new one starts with the company picked on the billing page.</summary>
    [ObservableProperty]
    public partial Choice<Company>? Company { get; set; }

    /// <summary>The company's colour, for the dot beside the picker.</summary>
    public string CompanyColour => Company?.Value.Colour ?? "grey";

    partial void OnCompanyChanged(Choice<Company>? value)
    {
        OnPropertyChanged(nameof(CompanyColour));
        OnPropertyChanged(nameof(CompanyNote));
        Recalculate();
    }

    /// <summary>What the company means for this document: its currency, VAT and where it goes.</summary>
    public string CompanyNote => Company?.Value is not { } c ? ""
        : string.Join(". ", new[]
        {
            CompanyBilling.Currency(c, documentSettings.Currency),
            CompanyBilling.VatRate(c) is { } rate ? $"VAT at {rate:0.##}%" : "No VAT",
            c.XeroTenantName is { Length: > 0 } org ? "Xero: " + org : null,
        }.OfType<string>()) + ".";

    private Company? PickedCompany => Company?.Value;

    /// <summary>The company it is from, for its Xero organisation, mailbox and branding.</summary>
    private string? CompanyIdNow => PickedCompany?.Id ?? stored?.Document.CompanyId;

    // A new document starts with the company last picked on Quotes, Invoices or Money; an old one shows its own.
    private void ShowCompany(string? id)
    {
        var choices = CompanyChoices;
        Company = choices.FirstOrDefault(c => c.Value.Id == id)
            ?? (stored is null ? choices.FirstOrDefault(c => c.Value.Id == services.Settings.BillingCompany) ?? choices.FirstOrDefault() : null);
    }

    [ObservableProperty]
    public partial string Vat { get; set; } = "";

    [ObservableProperty]
    public partial string VatLabel { get; set; } = "VAT";

    public bool HasVat => Vat.Length > 0;

    partial void OnVatChanged(string value) => OnPropertyChanged(nameof(HasVat));
}
