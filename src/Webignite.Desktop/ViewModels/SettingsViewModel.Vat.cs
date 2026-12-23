using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;

namespace Webignite.Desktop.ViewModels;

// Webignite's own VAT registration: from which day quotes and invoices carry VAT, the number, the rate and how often
// SARS wants a return. Shared with the other PC, as part of the document settings.
public partial class SettingsViewModel
{
    public IReadOnlyList<Choice<VatCategory>> VatCategories { get; } =
    [
        new("A: every two months, ending in odd months", VatCategory.A),
        new("B: every two months, ending in even months", VatCategory.B),
        new("C: every month", VatCategory.C),
    ];

    [ObservableProperty] public partial bool VatRegistered { get; set; }
    [ObservableProperty] public partial DateTime? VatFrom { get; set; }
    [ObservableProperty] public partial string VatNumber { get; set; } = "";
    [ObservableProperty] public partial string VatRate { get; set; } = "";
    [ObservableProperty] public partial Choice<VatCategory>? VatCategoryChoice { get; set; }
    [ObservableProperty] public partial string VatMessage { get; set; } = "";
    [ObservableProperty] public partial bool VatProblem { get; set; }

    private void LoadVat()
    {
        var vat = services.Settings.Documents.Vat;
        VatRegistered = vat.From is not null;
        VatFrom = vat.From?.ToDateTime(TimeOnly.MinValue);
        VatNumber = vat.Number ?? "";
        VatRate = vat.Rate.ToString("0.##", CultureInfo.CurrentCulture);
        VatCategoryChoice = VatCategories.First(c => c.Value == vat.Category);
        VatMessage = "";
    }

    [RelayCommand]
    private void SaveVat()
    {
        var problem = VatProblemWith(out var registration);
        VatProblem = problem is not null;
        if (problem is not null)
        {
            VatMessage = problem;
            return;
        }
        services.Settings.Documents = services.Settings.Documents with { Vat = registration };
        vatBoxes.Kept();
        VatMessage = registration.From is { } from
            ? $"Saved. Quotes and invoices dated from {from.ToString("d MMM yyyy", CultureInfo.CurrentCulture)} carry VAT at {registration.Rate.ToString("0.##", CultureInfo.CurrentCulture)}%."
            : "Saved. Quotes and invoices carry no VAT.";
    }

    private string? VatProblemWith(out VatRegistration registration)
    {
        var was = services.Settings.Documents.Vat;
        registration = was with { From = null };
        if (!VatRegistered)
            return null;
        DateOnly? from = VatFrom is { } day ? DateOnly.FromDateTime(day) : null;
        var typed = decimal.TryParse(VatRate.Trim().TrimEnd('%'), NumberStyles.Number, CultureInfo.CurrentCulture, out var rate);
        if (VatRules.RegistrationProblem(from, typed ? rate : null, VatNumber) is { } problem)
            return problem;
        registration = new VatRegistration
        {
            From = from,
            Number = VatNumber.Replace(" ", "", StringComparison.Ordinal),
            Rate = rate,
            Category = VatCategoryChoice?.Value ?? VatCategory.A,
        };
        return null;
    }
}
