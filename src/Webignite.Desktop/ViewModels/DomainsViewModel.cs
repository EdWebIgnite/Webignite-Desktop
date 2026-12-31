using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;
using Webignite.Core.Renewals;

namespace Webignite.Desktop.ViewModels;

public sealed record DomainKindChoice(string Label, RenewalKind Kind)
{
    public override string ToString() => Label;
}

public sealed record DomainPeriodChoice(string Label, int Months)
{
    public override string ToString() => Label;
}

/// <summary>Domains and hosting: what renews when, with reminders and renewal invoices drafted in time.</summary>
public partial class DomainsViewModel : ViewModelBase, IRefreshable, IHoldsWork
{
    public bool HoldsWork => ShowForm;

    private readonly AppServices services;
    private Renewal? editing;

    public DomainsViewModel(AppServices services)
    {
        this.services = services;
        Kinds = Enum.GetValues<RenewalKind>().Where(RenewalRules.IsWebsite).Select(k => new DomainKindChoice(RenewalRules.KindLabel(k), k)).ToList();
        ClearForm();
        Refresh();
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public IReadOnlyList<DomainKindChoice> Kinds { get; }
    private static readonly IReadOnlyList<DomainPeriodChoice> UsualPeriods = [new("Every month", 1), new("Every year", 12), new("Every 2 years", 24)];

    /// <summary>How often it renews: the usual ones, and the one being changed's own when it isn't among them.</summary>
    [ObservableProperty] public partial IReadOnlyList<DomainPeriodChoice> Periods { get; private set; } = UsualPeriods;
    public IReadOnlyList<string> ClientNames { get; private set; } = [];
    public ObservableCollection<DomainRowViewModel> Soon { get; } = [];
    public ObservableCollection<DomainRowViewModel> Later { get; } = [];

    public bool HasSoon => Soon.Count > 0;
    public bool HasLater => Later.Count > 0;
    public bool IsEmpty => Soon.Count == 0 && Later.Count == 0;

    [ObservableProperty] public partial bool ShowForm { get; set; }
    [ObservableProperty] public partial string FormTitle { get; set; } = "";
    [ObservableProperty] public partial string FormName { get; set; } = "";
    [ObservableProperty] public partial DomainKindChoice FormKind { get; set; }
    [ObservableProperty] public partial string FormClient { get; set; } = "";
    [ObservableProperty] public partial string FormProvider { get; set; } = "";
    [ObservableProperty] public partial DateTime? FormDate { get; set; }
    [ObservableProperty] public partial DomainPeriodChoice FormPeriod { get; set; }
    [ObservableProperty] public partial string FormCost { get; set; } = "";
    [ObservableProperty] public partial string FormPrice { get; set; } = "";
    [ObservableProperty] public partial string FormRemind { get; set; } = "30";
    [ObservableProperty] public partial string FormNotes { get; set; } = "";
    [ObservableProperty] public partial string FormMessage { get; set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";

    public bool HasMessage => Message.Length > 0;
    public bool HasFormMessage => FormMessage.Length > 0;

    partial void OnMessageChanged(string value) => OnPropertyChanged(nameof(HasMessage));
    partial void OnFormMessageChanged(string value) => OnPropertyChanged(nameof(HasFormMessage));

    [RelayCommand]
    private void New()
    {
        ClearForm();
        FormTitle = "Add a domain or hosting";
        ShowForm = true;
    }

    public void Edit(Renewal renewal)
    {
        editing = renewal;
        FormTitle = "Change " + renewal.Name;
        FormName = renewal.Name;
        FormKind = Kinds.First(k => k.Kind == renewal.Kind);
        FormClient = renewal.ClientName ?? "";
        FormProvider = renewal.Provider ?? "";
        FormDate = renewal.RenewsOn.ToDateTime(TimeOnly.MinValue);
        Periods = UsualPeriods.Any(p => p.Months == renewal.PeriodMonths) ? UsualPeriods
            : [.. UsualPeriods, new DomainPeriodChoice(RenewalRules.Repeats(renewal.PeriodMonths), renewal.PeriodMonths)];
        FormPeriod = Periods.First(p => p.Months == renewal.PeriodMonths);
        FormCost = renewal.Cost?.ToString("0.00", CultureInfo.InvariantCulture) ?? "";
        FormPrice = renewal.Price?.ToString("0.00", CultureInfo.InvariantCulture) ?? "";
        FormRemind = renewal.RemindDaysBefore.ToString();
        FormNotes = renewal.Notes ?? "";
        FormMessage = "";
        ShowForm = true;
    }

    /// <summary>What the open form holds that isn't saved, in words for the note on closing; null when nothing.</summary>
    internal string? Unsaved() => ShowForm && FormName.Trim().Length > 0 ? $"{FormName.Trim()} in Domains and hosting isn't saved." : null;

    [RelayCommand]
    private void CancelForm()
    {
        ClearForm();
        ShowForm = false;
    }

    [MemberNotNull(nameof(FormKind), nameof(FormPeriod))]
    private void ClearForm()
    {
        editing = null;
        FormName = FormClient = FormProvider = FormCost = FormPrice = FormNotes = FormMessage = "";
        FormKind = Kinds[0];
        Periods = UsualPeriods;
        FormPeriod = UsualPeriods[1];
        FormRemind = "30";
        FormDate = Today.AddYears(1).ToDateTime(TimeOnly.MinValue);
    }

    [RelayCommand]
    private void SaveForm()
    {
        var cost = Amount(FormCost, out var costOk);
        var price = Amount(FormPrice, out var priceOk);
        if (!costOk || !priceOk)
        {
            FormMessage = "Type amounts as numbers, like 99 or 250,00, or leave them empty.";
            return;
        }
        if (FormDate is not { } date)
        {
            FormMessage = "Pick the date it renews on.";
            return;
        }
        var renewal = (editing ?? new Renewal { Id = Renewal.NewId(), Name = "", RenewsOn = Today, Created = DateTimeOffset.UtcNow }) with
        {
            Name = FormName.Trim(),
            Kind = FormKind.Kind,
            ClientName = Blank(FormClient),
            Provider = Blank(FormProvider),
            RenewsOn = DateOnly.FromDateTime(date),
            PeriodMonths = FormPeriod.Months,
            Cost = cost,
            Price = price,
            RemindDaysBefore = int.TryParse(FormRemind.Trim(), out var days) ? days : -1,
            Notes = Blank(FormNotes),
        };
        if (RenewalRules.Check(renewal).FirstOrDefault() is { } problem)
        {
            FormMessage = problem;
            return;
        }
        // Onto the renewal as it is stored now: it may have been renewed since this opened.
        services.Store.SaveRenewal(editing is { } opened && Stored(opened) is { } now ? RenewalRules.ChangeOnto(now, opened, renewal) : renewal);
        services.CatchUpNow();
        ClearForm();
        ShowForm = false;
        Refresh();
    }

    private static decimal? Amount(string text, out bool ok)
    {
        ok = true;
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var value = Money.Parse(text);
        ok = value is not null;
        return value;
    }

    private static string? Blank(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private Renewal? Stored(Renewal renewal) => services.Store.ListRenewals().FirstOrDefault(r => r.Id == renewal.Id);

    public void MarkRenewed(Renewal renewal)
    {
        // Renewed on the other PC already, or gone: nothing to do twice.
        if (Stored(renewal) is not { } now || now.RenewsOn != renewal.RenewsOn)
        {
            Refresh();
            return;
        }
        renewal = now;
        var (next, expense) = services.Store.MarkRenewed(renewal, Today, CompanyBilling.ForCustomer(services.Documents.List(), renewal.ClientName) ?? services.OnlyCompany);
        Message = $"{renewal.Name} now renews on {next.RenewsOn:d MMM yyyy}."
                  + (renewal.Cost is > 0 ? $" {Money.Show(renewal.Cost.Value)} was added to this month's expenses." : "");
        Refresh();
        services.OfferUndo($"{renewal.Name} renewed, next on {next.RenewsOn:d MMM yyyy}", () =>
        {
            services.Store.UndoRenewed(renewal, expense);
            Message = "";
            services.CatchUpNow();
            Refresh();
        });
    }

    public void Remove(Renewal renewal)
    {
        renewal = Stored(renewal) ?? renewal;
        services.Store.DeleteRenewal(renewal.Id);
        Refresh();
        services.OfferUndo($"Removed {renewal.Name}", () =>
        {
            services.Store.SaveRenewal(renewal);
            services.CatchUpNow();
            Refresh();
        });
    }

    public void Refresh()
    {
        services.CatchUp();
        Soon.Clear();
        Later.Clear();
        foreach (var renewal in services.Store.ListRenewals().Where(r => RenewalRules.IsWebsite(r.Kind)))
        {
            var row = new DomainRowViewModel(renewal, RenewalRules.State(renewal, Today), this);
            (row.IsFine ? Later : Soon).Add(row);
        }
        ClientNames = ClientPicker.Names(services.Clients.List());
        OnPropertyChanged(nameof(ClientNames));
        OnPropertyChanged(nameof(HasSoon));
        OnPropertyChanged(nameof(HasLater));
        OnPropertyChanged(nameof(IsEmpty));
    }
}

public partial class DomainRowViewModel(Renewal renewal, RenewalState state, DomainsViewModel owner) : ViewModelBase
{
    public string Name => renewal.Name;
    public string Detail => string.Join("  ·  ", new[] { RenewalRules.KindLabel(renewal.Kind), renewal.ClientName ?? "Webignite", renewal.Provider }
        .Where(s => !string.IsNullOrWhiteSpace(s)));
    public bool IsOverdue => state == RenewalState.Overdue;
    public bool IsFine => state == RenewalState.Fine;

    public string When => RenewalRules.When(renewal, DateOnly.FromDateTime(DateTime.Today));

    public string Amounts => string.Join("  ·  ", new[]
    {
        renewal.Cost is { } cost ? $"Costs {Money.Show(cost)}" : null,
        renewal.Price is { } price ? $"Charge {Money.Show(price)}" : null,
    }.Where(s => s is not null));

    [ObservableProperty] public partial bool ConfirmingRemove { get; set; }

    [RelayCommand]
    private void Renewed() => owner.MarkRenewed(renewal);

    [RelayCommand]
    private void Change() => owner.Edit(renewal);

    [RelayCommand]
    private void AskRemove() => ConfirmingRemove = true;

    [RelayCommand]
    private void CancelRemove() => ConfirmingRemove = false;

    [RelayCommand]
    private void Remove() => owner.Remove(renewal);
}
