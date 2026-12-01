using CommunityToolkit.Mvvm.ComponentModel;
using Webignite.Core.Documents;
using Webignite.Core.People;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// The company switch on Quotes, Invoices, Money and Bills: All companies, or one, remembered on this PC so every
/// billing page shows the same one. Shown only when companies are set up.
/// </summary>
public sealed partial class CompanySwitch : ObservableObject
{
    private readonly AppServices services;
    private readonly Action changed;
    private readonly CompanySettings companies;
    private readonly bool starting;

    public CompanySwitch(AppServices services, Action changed)
    {
        this.services = services;
        this.changed = changed;
        companies = services.Settings.Companies;
        Choices = [new Choice<string?>("All companies", null), .. companies.Companies.Select(c => new Choice<string?>(c.Name, c.Id))];
        var saved = services.Settings.BillingCompany;
        // The page is still being made, and refreshes itself once it is.
        starting = true;
        Picked = Choices.FirstOrDefault(c => c.Value == saved) ?? Choices[0];
        starting = false;
    }

    public IReadOnlyList<Choice<string?>> Choices { get; }

    public bool IsShown => companies.Companies.Count > 0;

    [ObservableProperty]
    public partial Choice<string?> Picked { get; set; }

    /// <summary>The company picked, or null for all.</summary>
    public string? CompanyId => Picked?.Value;

    partial void OnPickedChanged(Choice<string?> value)
    {
        if (starting)
            return;
        services.Settings.BillingCompany = value?.Value;
        changed();
    }

    /// <summary>Whether something from this company shows.</summary>
    public bool Passes(string? companyId) => CompanyBilling.Passes(companyId, CompanyId);

    /// <summary>The badge for a row, when companies are set up and the list shows them all; null for none.</summary>
    public CompanyBadge? Badge(string? companyId) =>
        !IsShown || CompanyId is not null ? null
        : CompanyBilling.Of(companies, companyId) is { } c ? new CompanyBadge(c.Name, c.Colour)
        : new CompanyBadge("No company", "grey");
}

/// <summary>Which company a quote, invoice, bill or entry is from: a dot in its colour with its name.</summary>
public sealed record CompanyBadge(string Name, string Colour);
