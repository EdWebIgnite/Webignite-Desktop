using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;
using Webignite.Core.Tools;
using Webignite.Services;

namespace Webignite.Desktop.ViewModels;

/// <summary>A unit or a currency to pick.</summary>
public sealed record ConvertChoice(string Label, Unit? Unit = null, string? Currency = null);

public sealed record MeasureChoice(Measure Measure)
{
    public string Label => Converter.Label(Measure);
}

/// <summary>
/// The converter: currencies at the day's rate, sizes, weights and the rest. Rates are asked for only when currencies
/// are on screen and the kept ones are half a day old; without internet the last ones are used and their day is said.
/// </summary>
public sealed partial class ConverterToolViewModel : ViewModelBase
{
    private readonly AppServices services;
    private ExchangeRates rates;
    private bool filling;

    public ConverterToolViewModel(AppServices services)
    {
        this.services = services;
        rates = services.Settings.ExchangeRates;
        // Starting on sizes asks nothing of the internet; currencies do, once picked.
        Measure = Measures.First(m => m.Measure == Core.Tools.Measure.Distance);
    }

    public IReadOnlyList<MeasureChoice> Measures { get; } = [.. Enum.GetValues<Measure>().Select(m => new MeasureChoice(m))];

    [ObservableProperty] public partial MeasureChoice Measure { get; set; }
    [ObservableProperty] public partial IReadOnlyList<ConvertChoice> Choices { get; private set; } = [];
    [ObservableProperty] public partial ConvertChoice? From { get; set; }
    [ObservableProperty] public partial ConvertChoice? To { get; set; }
    [ObservableProperty] public partial string Amount { get; set; } = "1";
    [ObservableProperty] public partial string Answer { get; private set; } = "";

    /// <summary>What the answer rests on: the day of the rates, or why there are none.</summary>
    [ObservableProperty] public partial string Note { get; private set; } = "";
    [ObservableProperty] public partial bool IsAsking { get; private set; }

    public bool IsMoney => Measure.Measure == Core.Tools.Measure.Money;

    /// <summary>Done once the rates asked for have come or failed, for tests.</summary>
    public Task Loaded { get; private set; } = Task.CompletedTask;

    partial void OnMeasureChanged(MeasureChoice value)
    {
        OnPropertyChanged(nameof(IsMoney));
        Fill();
        if (IsMoney && rates.IsStale(DateTimeOffset.Now) && !IsAsking)
        {
            Loaded = Ask();
            Loaded.Forget("Reading the exchange rates");
        }
    }

    partial void OnAmountChanged(string value) => WorkOut();

    partial void OnFromChanged(ConvertChoice? value) => WorkOut();

    partial void OnToChanged(ConvertChoice? value) => WorkOut();

    private void Fill()
    {
        var (from, to) = (From?.Currency, To?.Currency);
        filling = true;
        Choices = IsMoney
            ? rates.IsEmpty ? [] : [.. rates.Currencies().Select(c => new ConvertChoice(c.Label, Currency: c.Code))]
            : [.. Converter.Units(Measure.Measure).Select(u => new ConvertChoice(u.Label, u))];
        // Currencies start from a dollar in the app's own money, or the other way round for someone who works in dollars.
        var own = Money.Currency;
        From = IsMoney ? Pick(from) ?? Pick(own == "USD" ? "EUR" : "USD") : Choices.ElementAtOrDefault(0);
        To = IsMoney ? Pick(to) ?? Pick(own) : Choices.ElementAtOrDefault(1);
        filling = false;
        WorkOut();

        ConvertChoice? Pick(string? code) => code is null ? null : Choices.FirstOrDefault(c => c.Currency == code);
    }

    [RelayCommand]
    private async Task Ask()
    {
        IsAsking = true;
        Note = "Getting today's rates…";
        var fresh = await RatesFeed.ReadAsync(services.WebHttp, DateTimeOffset.Now);
        IsAsking = false;
        if (fresh is not null)
            services.Settings.ExchangeRates = rates = fresh;
        if (IsMoney)
            Fill();
    }

    [RelayCommand]
    private void Swap() => (From, To) = (To, From);

    private void WorkOut()
    {
        if (filling)
            return;
        Note = !IsMoney || IsAsking ? Note : rates.IsEmpty ? "The rates couldn't be read. Check the internet, then try again."
            : $"Central bank rates of {rates.Date:d MMM yyyy}. Your bank's own rate will differ a little.";
        if (!IsMoney)
            Note = "";
        Answer = "";
        if (From is not { } from || To is not { } to || Calculator.Amount(Amount) is not { } amount)
            return;
        if (from.Currency is { } given && to.Currency is { } wanted)
            Answer = rates.Convert(amount, given, wanted) is { } money ? Money.Show(money, wanted) : "";
        else if (from.Unit is { } unit && to.Unit is { } other)
            Answer = Converter.Convert(amount, unit, other) is { } value ? $"{Converter.Show(value)} {other.Sign}" : "That number is too big.";
    }

    [RelayCommand]
    private async Task Copy(Avalonia.Controls.TopLevel? top)
    {
        if (Answer.Length > 0 && top?.Clipboard is { } clipboard)
            await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, Answer.Replace('\u00a0', ' '));
    }
}
