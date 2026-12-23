using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Data;

namespace Webignite.Desktop;

/// <summary>
/// Keeping a file as a spend's receipt from wherever it turns up: a mail's attachment, a file in Files, one picked on
/// the Cards tab or Money. The copy goes in the receipts folder as Money's own do (<c>services.Receipts</c>); the note
/// opens the cards, and Ctrl+Z takes the receipt off again.
/// </summary>
public static class ReceiptKeeping
{
    /// <summary>The card spends still wanting a receipt within a few days of a date, nearest first.</summary>
    public static IReadOnlyList<ReceiptDue> Near(AppServices services, DateOnly around) =>
        Cards.ReceiptsNear(services.Settings.Cards,
            services.Store.ListEntries(around.AddDays(-Cards.ReceiptDaysNear), around.AddDays(Cards.ReceiptDaysNear)), around, DateTimeOffset.Now);

    /// <summary>
    /// "Save as the receipt for a card spend" (or the header given): the spends near the date, each keeping what
    /// <paramref name="read"/> gives, the file's name and its bytes, or nothing when it can't be read.
    /// </summary>
    public static MenuLine Menu(AppServices services, DateOnly around, Func<(string Name, byte[] Data)?> read, string header = "Save as the receipt for a card spend", Action? refresh = null) =>
        MenuLine.Sub(header, [.. Near(services, around).Select(due => new MenuLine(Cards.ReceiptChoice(due, System.Globalization.CultureInfo.CurrentCulture), () =>
        {
            if (read() is { } file)
                Keep(services, due.Entry, file.Name, file.Data, refresh);
        }) { Tip = due.Card?.Name })], $"No card spend within {Cards.ReceiptDaysNear} days is waiting for a receipt");

    /// <summary>Keeps a file from this PC as the spend's receipt. False when it couldn't, with a note saying why.</summary>
    public static bool Attach(AppServices services, MoneyEntry entry, string path, Action? refresh = null)
    {
        byte[] data;
        try
        {
            data = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Reading a receipt", e);
            services.ShowNote?.Invoke("Couldn't add the receipt", e.Message, null);
            return false;
        }
        return Keep(services, entry, Path.GetFileName(path), data, refresh);
    }

    /// <summary>
    /// Keeps the bytes as the receipt of a spend still wanting one, with no note and no Undo of its own: the morning
    /// sweep's sure matches, which the Your morning card undoes together. Null when the spend is gone, has a receipt
    /// already, or the file couldn't be written.
    /// </summary>
    public static EntryReceipt? KeepQuietly(AppServices services, string entryId, DateOnly date, string fileName, byte[] data)
    {
        if (services.Store.ListEntries(date, date).FirstOrDefault(e => e.Id == entryId) is not { Receipt: null } now)
            return null;
        try
        {
            var receipt = services.Receipts.Keep(now.Id, fileName, data);
            services.Store.SaveEntry(now with { Receipt = receipt });
            return receipt;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Keeping a receipt from mail", e);
            return null;
        }
    }

    /// <summary>Takes a receipt kept by <see cref="KeepQuietly"/> off again, if the spend still has that one.</summary>
    public static void TakeOff(AppServices services, string entryId, DateOnly date, string fileName)
    {
        if (services.Store.ListEntries(date, date).FirstOrDefault(e => e.Id == entryId) is { Receipt: { } receipt } now && receipt.FileName == fileName)
            services.Store.SaveEntry(now with { Receipt = null });
    }

    /// <summary>Keeps the bytes as the spend's receipt, on the spend as it is stored now. False when it couldn't.</summary>
    public static bool Keep(AppServices services, MoneyEntry entry, string fileName, byte[] data, Action? refresh = null)
    {
        var now = services.Store.ListEntries(entry.Date, entry.Date).FirstOrDefault(e => e.Id == entry.Id) ?? entry;
        EntryReceipt receipt;
        Func<EntryReceipt?> putBack;
        try
        {
            putBack = services.Receipts.PutBack(now);
            receipt = services.Receipts.Keep(now.Id, fileName, data);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Keeping a receipt", e);
            services.ShowNote?.Invoke("Couldn't add the receipt", e.Message, null);
            return false;
        }
        services.Store.SaveEntry(now with { Receipt = receipt });
        refresh?.Invoke();
        var what = $"{now.Party ?? "the spend"}, {Money.Show(now.Amount)}";
        services.ShowNote?.Invoke("Receipt kept", $"{fileName} is the receipt for {what}. Click to see the cards; Ctrl+Z takes it off again.", () => services.Go.Cards());
        services.Undo.Add($"Kept the receipt for {what}", () =>
        {
            try
            {
                if (services.Store.ListEntries(now.Date, now.Date).FirstOrDefault(e => e.Id == now.Id) is { } then)
                    services.Store.SaveEntry(then with { Receipt = putBack() });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                AppLog.Write("Putting a receipt back", e);
                services.ShowNote?.Invoke("Couldn't put the receipt back", e.Message, null);
            }
            refresh?.Invoke();
        });
        return true;
    }
}
