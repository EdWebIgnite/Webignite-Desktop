using System.Text;
using Webignite.Core.Finance;
using Webignite.Data;

namespace Webignite.Desktop;

/// <summary>
/// Card statements brought in on the Cards tab are kept as copies on this PC (<c>statements/{id}/{name}</c> in the data
/// folder, listed in setting <c>card-statements</c>), so the month-end pack can put each month's in. A statement brought
/// in again with the same name and days takes the place of the copy before.
/// </summary>
public static class CardStatementKeeping
{
    public static string Folder => Path.Combine(DataPaths.Root(), "statements");

    /// <summary>Keeps the statement's file for a card, covering the days its lines run over. Null when it has no lines.</summary>
    public static CardStatementFile? Keep(AppServices services, Card card, string fileName, string text, IReadOnlyList<BankLine> lines)
    {
        if (lines.Count == 0)
            return null;
        var name = Path.GetFileName(fileName);
        var from = lines.Min(l => l.Date);
        var to = lines.Max(l => l.Date);
        var kept = services.Settings.CardStatements;
        var same = kept.FirstOrDefault(k => k.CardId == card.Id && k.From == from && k.To == to && string.Equals(k.FileName, name, StringComparison.OrdinalIgnoreCase));
        var file = new CardStatementFile { Id = same?.Id ?? MoneyEntry.NewId(), CardId = card.Id, FileName = name, From = from, To = to, Kept = DateTimeOffset.UtcNow };
        var path = Path.Combine(Folder, file.Id, string.Join("_", name.Split(Path.GetInvalidFileNameChars())));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, Encoding.UTF8);
        services.Settings.CardStatements = CardStatementFile.With(kept, file);
        return file;
    }

    /// <summary>The kept copy's path, or null when it isn't on this PC.</summary>
    public static string? PathOf(CardStatementFile file)
    {
        var path = Path.Combine(Folder, file.Id, string.Join("_", file.FileName.Split(Path.GetInvalidFileNameChars())));
        return File.Exists(path) ? path : null;
    }
}
