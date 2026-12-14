using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Xero;

namespace Webignite.Desktop.ViewModels;

// Settings, Xero, Deleted in Ignis only: quotes and invoices deleted here that Xero still has. Ignis doesn't bring
// them in from Xero again until one is brought back here.
public partial class SettingsViewModel
{
    public ObservableCollection<XeroLeftOutRow> XeroLeftOut { get; } = [];

    public bool ShowXeroLeftOut => ShowXero && XeroLeftOut.Count > 0;

    private void LoadXeroLeftOut()
    {
        XeroLeftOut.Clear();
        foreach (var left in services.Documents.LeftOut().OrderByDescending(l => l.Deleted))
            XeroLeftOut.Add(new XeroLeftOutRow(left, this));
        OnPropertyChanged(nameof(ShowXeroLeftOut));
    }

    internal void BringBack(XeroLeftOut left)
    {
        services.Documents.BringBack(left.XeroId);
        services.ShowNote?.Invoke("Brought back", $"{XeroLeftOuts.Line(left)} comes back the next time Ignis reads Xero.", null);
        LoadXeroLeftOut();
    }
}

/// <summary>A quote or invoice deleted in Ignis that Xero still has.</summary>
public sealed partial class XeroLeftOutRow(XeroLeftOut left, SettingsViewModel page)
{
    public string Line => XeroLeftOuts.Line(left);
    public string When => $"Deleted {left.Deleted.ToLocalTime():d}" + (left.Total is { } total ? $" · {Webignite.Core.Documents.Money.Show(total)}" : "");

    [RelayCommand]
    private void BringBack() => page.BringBack(left);
}
