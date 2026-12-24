using System.Globalization;
using Webignite.Core.Documents;
using Webignite.Core.Files;

namespace Webignite.Core.Mail;

/// <summary>The folders on this PC Claude and ChatGPT may attach files from and save attachments into. Kept on this PC only.</summary>
public sealed record AssistantFolders
{
    public IReadOnlyList<string> Folders { get; init; } = [];
}

/// <summary>
/// Rules for Claude and ChatGPT handling attachments: reading what a mail carries, saving it, and putting files on
/// the drafts they save. Files on the PC are reached only inside the folders Eddie chose (and the client folders),
/// so a mail with hidden instructions can't get an assistant to attach something from elsewhere or drop a program
/// where the computer would run it.
/// </summary>
public static class AssistantFiles
{
    /// <summary>The setting that holds <see cref="AssistantFolders"/>.</summary>
    public const string SettingName = "assistant-folders";

    /// <summary>All the files on one draft together, as most mail servers (Gmail among them) take no more.</summary>
    public const long MostPerMail = 25L * 1024 * 1024;

    /// <summary>The longest text an assistant gets back from one attachment.</summary>
    public const int MostText = 60_000;

    /// <summary>What an attachment holds, as far as reading it goes.</summary>
    public enum Kind
    {
        Text,
        Pdf,
        Word,
        Sheet,
        Picture,
        None,
    }

    private static readonly HashSet<string> Pictures = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp" };

    private static readonly HashSet<string> Texts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".csv", ".log", ".html", ".htm", ".json", ".xml", ".ics", ".vcf", ".eml",
    };

    // Programs, scripts and shortcuts: nothing an assistant has any business saving or attaching.
    private static readonly HashSet<string> Risky = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".scr", ".pif", ".msi", ".msp", ".msix", ".appx", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe",
        ".js", ".jse", ".wsf", ".wsh", ".hta", ".lnk", ".url", ".dll", ".sys", ".cpl", ".reg", ".jar", ".scf", ".inf",
        ".application", ".gadget", ".iso", ".img", ".vhd", ".vhdx", ".docm", ".xlsm", ".pptm", ".dotm", ".xltm",
        // The same on a Mac.
        ".app", ".command", ".tool", ".terminal", ".sh", ".zsh", ".dmg", ".pkg", ".mpkg", ".scpt", ".scptd", ".applescript",
        ".workflow", ".action", ".mobileconfig", ".webloc", ".fileloc", ".inetloc",
    };

    /// <summary>What a file holds, from its name, or its type when the name says nothing.</summary>
    public static Kind KindOf(string fileName, string? contentType = null)
    {
        var extension = Path.GetExtension(fileName);
        if (Pictures.Contains(extension))
            return Kind.Picture;
        if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return Kind.Pdf;
        if (extension.Equals(".docx", StringComparison.OrdinalIgnoreCase))
            return Kind.Word;
        if (extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
            return Kind.Sheet;
        if (Texts.Contains(extension))
            return Kind.Text;
        var type = (contentType ?? "").Trim().ToLowerInvariant();
        return type switch
        {
            "image/png" or "image/jpeg" or "image/gif" or "image/webp" or "image/bmp" => Kind.Picture,
            "application/pdf" => Kind.Pdf,
            "message/rfc822" or "text/calendar" => Kind.Text,
            _ when type.StartsWith("text/", StringComparison.Ordinal) => Kind.Text,
            _ => Kind.None,
        };
    }

    /// <summary>A program, script, shortcut or file with macros: never saved or attached by an assistant.</summary>
    public static bool IsRisky(string fileName) =>
        Risky.Contains(Path.GetExtension(fileName.TrimEnd('.', ' ')));

    /// <summary>The folders an assistant may use: the ones Eddie chose and the main client folder, without repeats.</summary>
    public static IReadOnlyList<string> Roots(AssistantFolders chosen, string? clientRoot)
    {
        var all = new List<string>();
        foreach (var folder in chosen.Folders.Append(clientRoot ?? ""))
        {
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder.Trim()))
                continue;
            var full = Normal(folder);
            if (!all.Any(f => string.Equals(f, full, PathCase)))
                all.Add(full);
        }
        return all;
    }

    /// <summary>
    /// Whether a full path is one of these folders or inside one. ".." is worked out first, and a folder only counts
    /// whole, so C:\Work doesn't let in C:\Workings.
    /// </summary>
    public static bool IsInside(string path, IEnumerable<string> roots)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            return false;
        var full = Normal(path);
        return roots.Any(root =>
        {
            var folder = Normal(root);
            return string.Equals(full, folder, PathCase)
                || full.StartsWith(folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar, PathCase);
        });
    }

    /// <summary>
    /// Why a folder can't be offered to assistants, or null when it can: a whole drive or the whole user folder lets in
    /// far too much, and Ignis's own data folder (its database and key) is never reachable, nor any folder holding it.
    /// </summary>
    public static string? WhyNotFolder(string folder, string home, string dataFolder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder.Trim()))
            return "Pick a folder.";
        var full = Normal(folder);
        if (string.Equals(full, Normal(Path.GetPathRoot(full) ?? full), PathCase))
            return "That's a whole drive. Pick a folder inside it, such as one for your work documents.";
        if (!string.IsNullOrWhiteSpace(home) && string.Equals(full, Normal(home), PathCase))
            return "That's your whole user folder. Pick one inside it, such as Documents.";
        if (!string.IsNullOrWhiteSpace(dataFolder) && (IsInside(full, [dataFolder]) || IsInside(dataFolder, [full])))
            return "Ignis keeps its own data there, which Claude and ChatGPT never reach. Pick another folder.";
        return null;
    }

    /// <summary>A name not yet taken in a folder: "Quote.pdf", then "Quote (2).pdf", so nothing is ever written over.</summary>
    public static string FreeName(string name, Func<string, bool> taken)
    {
        if (!taken(name))
            return name;
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        for (var n = 2; ; n++)
        {
            var next = $"{stem} ({n.ToString(CultureInfo.InvariantCulture)}){extension}";
            if (!taken(next))
                return next;
        }
    }

    /// <summary>Why the files together are too big for one mail, or null when they fit.</summary>
    public static string? TooBig(IEnumerable<long> sizes)
    {
        var total = sizes.Sum();
        return total > MostPerMail
            ? $"The attachments come to {FileSizes.Format(total)}, more than the {FileSizes.Format(MostPerMail)} one mail can carry. Leave some out, or share a link instead."
            : null;
    }

    /// <summary>
    /// Why an assistant may not attach this quote or invoice, or null when it may. Only one that has already gone to
    /// the client (approved, issued, emailed or accepted) can be attached: a draft is emailed by Eddie from the quote
    /// or invoice itself, so it is approved and marked sent in Xero on the way, which an assistant never does.
    /// </summary>
    public static string? WhyNotAttach(StoredDocument stored)
    {
        var name = stored.Document.Kind == DocumentKind.Quote ? "quote" : "invoice";
        if (stored.Settled?.As is Settlement.Voided or Settlement.Deleted || stored.Own?.Voided is not null)
            return $"That {name} was voided, so it isn't sent to anyone.";
        var gone = stored.Status == DocumentStatus.Issued
            || stored.Delivery.Approved is not null
            || stored.Delivery.Emailed is not null
            || (stored.Xero.Status ?? "").ToUpperInvariant() is "AUTHORISED" or "PAID" or "SENT" or "ACCEPTED" or "DECLINED" or "INVOICED";
        return gone ? null
            : $"That {name} is still a draft. The user emails it from the {name} itself (the email button there), "
              + "so it is approved and marked sent in Xero on the way; tell them it's ready instead of attaching it.";
    }

    /// <summary>
    /// Which of a mail's attachments is meant: by its number in the list (1 for the first) or its file name, whole or
    /// the one name it is part of. Null when none or more than one fits.
    /// </summary>
    public static MailAttachment? Pick(IReadOnlyList<MailAttachment> attachments, string? which)
    {
        var wanted = (which ?? "").Trim();
        if (wanted.Length == 0)
            return attachments.Count == 1 ? attachments[0] : null;
        var isNumber = int.TryParse(wanted, NumberStyles.None, CultureInfo.InvariantCulture, out var number);
        if (isNumber && number >= 1 && number <= attachments.Count)
            return attachments[number - 1];
        if (attachments.FirstOrDefault(a => a.FileName.Equals(wanted, StringComparison.OrdinalIgnoreCase)) is { } same)
            return same;
        // A number past the end is a mistake, not part of a name: "4" mustn't pick "QU-0042.pdf".
        if (isNumber)
            return null;
        var part = attachments.Where(a => a.FileName.Contains(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        return part.Count == 1 ? part[0] : null;
    }

    /// <summary>A file name an assistant gave, made safe: no folders, nothing Windows refuses, never empty.</summary>
    public static string SafeName(string? name, string fallback = "attachment")
    {
        var clean = Path.GetFileName((name ?? "").Replace('\\', '/'));
        foreach (var bad in Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']))
            clean = clean.Replace(bad, '_');
        clean = clean.Trim().TrimEnd('.', ' ');
        return clean.Length > 0 ? clean : fallback;
    }

    /// <summary>The usual type for a file name, for an attachment made from text or bytes.</summary>
    public static string ContentType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".txt" or ".md" or ".log" => "text/plain",
        ".csv" => "text/csv",
        ".html" or ".htm" => "text/html",
        ".json" => "application/json",
        ".xml" => "application/xml",
        ".ics" => "text/calendar",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        ".zip" => "application/zip",
        _ => "application/octet-stream",
    };

    /// <summary>Text cut to <see cref="MostText"/>, saying so when it was.</summary>
    public static string Cut(string text) =>
        text.Length <= MostText ? text : text[..MostText] + $"\n\n[Cut here: the attachment has {text.Length.ToString("N0", CultureInfo.InvariantCulture)} characters in all.]";

    private static StringComparison PathCase => PathRules.Case;

    private static string Normal(string path)
    {
        var full = PathRules.OneName(Path.GetFullPath(path.Trim()));
        var root = Path.GetPathRoot(full) ?? "";
        return full.Length > root.Length ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : full;
    }
}
