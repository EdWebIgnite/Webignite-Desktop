using Webignite.Core.Tools;

namespace Webignite.Services;

/// <summary>
/// The day's exchange rates from Frankfurter (api.frankfurter.dev), which passes on the central banks' reference rates
/// free of charge and without a key. Asked only when the converter shows currencies, and nothing about the person is sent.
/// </summary>
public static class RatesFeed
{
    public static readonly Uri Address = new("https://api.frankfurter.dev/v1/latest?base=EUR");

    /// <summary>Today's rates, or null when they can't be had (no internet, the service down or answering something else).</summary>
    public static async Task<ExchangeRates?> ReadAsync(HttpClient http, DateTimeOffset now, CancellationToken cancel = default)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            return ExchangeRates.Read(await http.GetStringAsync(Address, limit.Token), now);
        }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !cancel.IsCancellationRequested)
        {
            return null;
        }
    }
}
