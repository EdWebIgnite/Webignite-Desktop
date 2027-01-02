using System.Text.RegularExpressions;
using Webignite.Core.Clients;

namespace Webignite.Core.Files;

/// <summary>One of the person's own rules for the folder tidy-up: a file with these words in its name, of this kind, belongs in a folder.</summary>
public sealed record TidyRule
{
    public required string Id { get; init; }

    /// <summary>Words that must all be in the file's name, in any order. Empty takes every name, when a kind is picked.</summary>
    public string Words { get; init; } = "";

    public KindFilter Kind { get; init; }

    public string Folder { get; init; } = "";
}

/// <summary>The folder tidy-up's rules and the folder it looks through. Kept on this PC, as folders differ from one to the next.</summary>
public sealed record TidySettings
{
    /// <summary>The folder looked through last; null for Downloads.</summary>
    public string? Folder { get; init; }

    public IReadOnlyList<TidyRule> Rules { get; init; } = [];
}

/// <summary>
/// A folder of a client's or a project's, and what in a file's name says that the file belongs there: names, and the
/// numbers of their quotes and invoices. A project goes with its client, by their names in <see cref="With"/>.
/// </summary>
public sealed record TidyPlace(string Folder, string Who, IReadOnlyList<string> Names, IReadOnlyList<string>? Numbers = null, IReadOnlyList<string>? With = null);

/// <summary>Where a file could go, and why, e.g. "Trimax is in the name".</summary>
public sealed record TidySuggestion(string Folder, string Why);

/// <summary>
/// The folder tidy-up: where the files lying loose in a folder such as Downloads belong. It only suggests. The
/// person's own rules come first, then the clients and projects named in a file's name.
/// </summary>
public static partial class FolderTidy
{
    /// <summary>Names a browser or Office gives a file it is still busy with, or that are nobody's to file.</summary>
    private static readonly HashSet<string> Unfinished = new(StringComparer.OrdinalIgnoreCase)
        { ".crdownload", ".part", ".partial", ".download", ".opdownload", ".tmp", ".temp", ".ini", ".lnk" };

    /// <summary>Whether a file is left out altogether: a folder, still downloading, open in Office, or changed in the last minute.</summary>
    public static bool LeftOut(FileEntry entry, DateTime now) =>
        entry.IsFolder || Unfinished.Contains(Path.GetExtension(entry.Name)) || entry.Name.StartsWith("~$", StringComparison.Ordinal)
        || entry.Name.StartsWith('.') || (entry.Modified <= now && now - entry.Modified < TimeSpan.FromMinutes(1));

    /// <summary>Where a file belongs, or null when nothing says so, or two places say so equally. Never the folder it is in.</summary>
    public static TidySuggestion? Suggest(FileEntry entry, IEnumerable<TidyRule> rules, IReadOnlyList<TidyPlace> places)
    {
        if (rules.FirstOrDefault(r => Fits(entry, r)) is { } rule)
            return FilePaths.IsIn(entry.Path, rule.Folder) ? null : new TidySuggestion(rule.Folder, "Your rule: " + Say(rule));
        var words = Split(Path.GetFileNameWithoutExtension(entry.Name));
        var found = places.Select(p => (Place: p, Hit: Hit(p, words, entry.Name))).Where(f => f.Hit.Weight > 0).ToList();
        if (found.Count == 0)
            return null;
        var most = found.Max(f => f.Hit.Weight);
        var best = found.Where(f => f.Hit.Weight == most).DistinctBy(f => f.Place.Folder, StringComparer.OrdinalIgnoreCase).ToList();
        if (best.Count != 1 || FilePaths.IsIn(entry.Path, best[0].Place.Folder))
            return null;
        return new TidySuggestion(best[0].Place.Folder, best[0].Hit.Why);
    }

    private static (int Weight, string Why) Hit(TidyPlace place, IReadOnlyList<string> words, string fileName)
    {
        // A number is the surest thing: INV-0042 is one client's and no other's.
        if (place.Numbers?.FirstOrDefault(n => HasNumber(fileName, n)) is { } number)
            return (1000, $"{number} is {place.Who}'s");
        var with = place.With ?? [];
        var theirs = with.Select(n => Weigh(n, words)).DefaultIfEmpty(0).Max();
        var name = "";
        var weight = 0;
        foreach (var n in place.Names)
        {
            var w = Weigh(n, words);
            // A project called only "Website" could be anybody's, so it counts when its client is named as well.
            if (w > weight && (place.With is null || theirs > 0 || Split(n).Count > 1))
                (name, weight) = (n, w);
        }
        return weight == 0 ? (0, "") : (weight + theirs, $"{name.Trim()} is in the name");
    }

    /// <summary>How much of a file's name a client's or project's name takes up, or 0 when it isn't in it.</summary>
    private static int Weigh(string name, IReadOnlyList<string> words)
    {
        var key = Split(name).Where(w => w is not ("pty" or "ltd" or "cc" or "inc" or "llc" or "the")).ToList();
        var letters = key.Sum(w => w.Length);
        if (letters < 2)
            return 0;
        for (var i = 0; i + key.Count <= words.Count; i++)
        {
            if (words.Skip(i).Take(key.Count).SequenceEqual(key))
                return letters;
        }
        // "KarooCoffee-logo.png" and "karoocoffee.pdf": a long enough name written as one word.
        var joined = string.Concat(key);
        return joined.Length >= 6 && words.Any(w => w == joined) ? letters : 0;
    }

    private static bool HasNumber(string fileName, string number)
    {
        number = number.Trim();
        // "12" alone is in half of all file names.
        if (number.Length < 5 || !number.Any(char.IsDigit))
            return false;
        var at = fileName.IndexOf(number, StringComparison.OrdinalIgnoreCase);
        return at >= 0 && (at == 0 || !char.IsLetterOrDigit(fileName[at - 1]))
            && (at + number.Length == fileName.Length || !char.IsLetterOrDigit(fileName[at + number.Length]));
    }

    /// <summary>A name's words in small letters, split at anything that isn't a letter or a digit.</summary>
    private static List<string> Split(string name) =>
        [.. ClientDirectory.Key(new string([.. name.Select(c => char.IsLetterOrDigit(c) ? c : ' ')])).Split(' ', StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>Whether a rule takes a file: every word of it in the name (as part of a longer word too), and the kind right.</summary>
    public static bool Fits(FileEntry entry, TidyRule rule)
    {
        var words = rule.Words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (rule.Folder.Trim().Length == 0 || (words.Length == 0 && rule.Kind == KindFilter.All))
            return false;
        return words.All(w => entry.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase))
            && FileFilters.Keeps(entry, rule.Kind, DateFilter.Any, default);
    }

    /// <summary>A rule in words: PDFs with "statement" in the name.</summary>
    public static string Say(TidyRule rule)
    {
        var kind = rule.Kind == KindFilter.All ? "Files" : FileFilters.Name(rule.Kind);
        return string.IsNullOrWhiteSpace(rule.Words) ? kind : $"{kind} with \"{rule.Words.Trim()}\" in the name";
    }

    /// <summary>
    /// The rule for files like one the person found a folder for: the words of its name without the numbers, dates and
    /// "(1)" that differ from one to the next, and its kind. Null when nothing is left to go by.
    /// </summary>
    public static TidyRule? Like(FileEntry entry, string folder, string id)
    {
        var words = Letters().Matches(Path.GetFileNameWithoutExtension(entry.Name)).Select(m => m.Value).Where(w => w.Length > 2 && !Common.Contains(w)).Take(3).ToList();
        if (words.Count == 0)
            return null;
        var kind = new[] { KindFilter.Pictures, KindFilter.Pdfs, KindFilter.Documents, KindFilter.Videos, KindFilter.Zips }
            .FirstOrDefault(k => FileFilters.Keeps(entry, k, DateFilter.Any, default));
        return new TidyRule { Id = id, Words = string.Join(' ', words), Kind = kind, Folder = folder };
    }

    // Words that say nothing about what a file is, and the months, which change from one statement to the next.
    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "copy", "final", "new", "the", "and", "for", "img", "dsc", "scan", "file", "download", "untitled", "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep",
        "sept", "oct", "nov", "dec", "january", "february", "march", "april", "june", "july", "august", "september", "october", "november", "december",
    };

    // Runs of letters that no digit touches, so the code in "a4f9c2" isn't taken for a word.
    [GeneratedRegex(@"(?<![\p{L}\d])\p{L}+(?![\p{L}\d])")]
    private static partial Regex Letters();

    /// <summary>Adds a rule on top, or says what's missing. The same words and kind take the place of the rule that had them.</summary>
    public static (TidySettings? Changed, string Problem) Add(TidySettings settings, TidyRule rule)
    {
        if (string.IsNullOrWhiteSpace(rule.Folder))
            return (null, "Pick the folder they go to.");
        if (string.IsNullOrWhiteSpace(rule.Words) && rule.Kind == KindFilter.All)
            return (null, "Type a word from the name, or pick a kind of file.");
        var clean = rule with { Words = string.Join(' ', rule.Words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), Folder = rule.Folder.Trim() };
        var others = settings.Rules.Where(r => r.Kind != clean.Kind || !string.Equals(r.Words, clean.Words, StringComparison.OrdinalIgnoreCase));
        return (settings with { Rules = [clean, .. others] }, "");
    }

    public static TidySettings Remove(TidySettings settings, string id) => settings with { Rules = [.. settings.Rules.Where(r => r.Id != id)] };

    /// <summary>The settings after a folder moved or was renamed in Ignis: rules follow it.</summary>
    public static TidySettings Moved(TidySettings settings, string from, string to) => settings with
    {
        Folder = settings.Folder is { } folder ? FilePaths.Follow(folder, from, to) : null,
        Rules = [.. settings.Rules.Select(r => r with { Folder = FilePaths.Follow(r.Folder, from, to) })],
    };

    /// <summary>What was found, e.g. "24 files, 9 with a place to go."</summary>
    public static string Summary(int files, int placed) => files == 0
        ? "Nothing lying loose here."
        : (files == 1 ? "1 file, " : $"{files:N0} files, ") + (placed == 0 ? "and nothing says where they go yet. Pick a folder for one and Ignis can remember it." : $"{placed:N0} with a place to go.");
}
