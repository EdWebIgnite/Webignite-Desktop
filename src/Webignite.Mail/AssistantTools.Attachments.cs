using System.ComponentModel;
using System.Text;
using System.Text.Json.Serialization;
using MimeKit;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Files;
using Webignite.Core.Mail;
using Webignite.Core.People;
using Webignite.Data;

namespace Webignite.Mail;

/// <summary>
/// What needs the PDF and picture libraries, which live in Webignite.Tools and are kept out of this project: the
/// connector passes them in.
/// </summary>
public interface IAssistantFileHelp
{
    /// <summary>The text in a PDF; empty for a scan with no text in it.</summary>
    string PdfText(byte[] pdf);

    /// <summary>A picture small enough for an assistant to look at (big photos made smaller), or null when it can't be read.</summary>
    (byte[] Data, string ContentType)? FitPicture(byte[] data);

    /// <summary>A quote or invoice as Ignis prints it.</summary>
    byte[] DocumentPdf(DocumentSheet sheet);
}

public sealed partial class AssistantTools
{
    /// <summary>One file to put on a draft. Exactly one way of saying where it comes from is filled in.</summary>
    public sealed record DraftFile
    {
        [JsonPropertyName("mail_id"), Description("Attach a file from this mail (an id from search_mail), named by `attachment`.")]
        public string? MailId { get; init; }

        [JsonPropertyName("attachment"), Description("With mail_id: the attachment's file name or its number in read_mail's list (1 for the first).")]
        public string? Attachment { get; init; }

        [JsonPropertyName("document"), Description("Attach a quote or invoice as a PDF, by its number, e.g. INV-0107 or QU-0042. Only one already sent to the client can be attached.")]
        public string? Document { get; init; }

        [JsonPropertyName("path"), Description("Attach a file on the user's PC by its full path. Only files in the folders the user lets assistants use (list_file_folders).")]
        public string? Path { get; init; }

        [JsonPropertyName("client"), Description("Attach a file from this client's folder, named by `file` (a name or a path inside that folder).")]
        public string? Client { get; init; }

        [JsonPropertyName("file"), Description("With client: the file's name or its path inside the client's folder, e.g. Proofs/home.png.")]
        public string? File { get; init; }

        [JsonPropertyName("name"), Description("With text or base64: the file name to give it, e.g. Notes.txt, Schedule.csv or Proposal.pdf.")]
        public string? Name { get; init; }

        [JsonPropertyName("text"), Description("Attach a file you wrote, as text (for .txt, .csv, .md, .html, .ics and the like).")]
        public string? Text { get; init; }

        [JsonPropertyName("base64"), Description("Attach a file you made, as base64 (for a PDF, Word or Excel file, or a picture).")]
        public string? Base64 { get; init; }
    }

    public sealed record AttachmentText(string Warning, string Mail, string FileName, string ContentType, string Size, string? Text, string? Note);

    /// <summary>What an assistant gets back for one attachment: its text, or a picture to look at, with a note.</summary>
    public sealed record AttachmentRead(AttachmentText About, byte[]? Picture, string? PictureType);

    public sealed record AttachmentSaved(string Path, string FileName, string Size, string Message);

    public sealed record FolderList(IReadOnlyList<string> Folders, string Note);

    /// <summary>The folders an assistant may attach files from and save attachments into.</summary>
    public FolderList ListFileFolders()
    {
        var roots = Roots();
        return new FolderList(roots, roots.Count == 0
            ? "None yet: the user adds them in Ignis, Settings, Claude and ChatGPT. Attachments can still be read, saved to a client's folder once client folders are set up, and files you make can be attached."
            : "Files inside these folders, and their subfolders, can be attached to drafts, and attachments saved into them. Nothing else on the PC can be reached.");
    }

    /// <summary>
    /// Reads one attachment: the text of a PDF, Word, Excel or text file, or a picture for the assistant to look at.
    /// What comes back is from outside, as the mail is.
    /// </summary>
    public async Task<AttachmentRead> ReadAttachmentAsync(string id, string? which, CancellationToken cancel = default)
    {
        var (account, summary, mime, picked) = await PickAttachmentAsync(id, which, cancel);
        var bytes = AttachmentBytes(mime, picked.Index);
        var mailName = $"\"{summary.Subject}\" from {summary.From?.ToString() ?? "unknown"}";
        AttachmentRead Done(string? text, string? note, byte[]? picture = null, string? type = null) => new(
            new AttachmentText(AssistantMail.Warning, mailName, picked.FileName, picked.ContentType, FileSizes.Format(bytes.LongLength),
                text is null ? null : AssistantFiles.Cut(text), note),
            picture, type);

        if (bytes.LongLength > FileSearch.LargestToLookInside)
            return Done(null, "Too big to read here. save_attachment can save it into a folder for the user instead.");
        try
        {
            switch (AssistantFiles.KindOf(picked.FileName, picked.ContentType))
            {
                case AssistantFiles.Kind.Picture:
                    if ((files?.FitPicture(bytes) ?? (bytes.Length <= 4 * 1024 * 1024 ? (bytes, picked.ContentType) : null)) is { } fit)
                        return Done(null, "The picture is attached for you to look at.", fit.Data, fit.ContentType);
                    return Done(null, "This picture couldn't be read. save_attachment can save it for the user.");
                case AssistantFiles.Kind.Pdf:
                    if (files is null)
                        return Done(null, "PDFs can't be read here.");
                    var pdf = files.PdfText(bytes);
                    return string.IsNullOrWhiteSpace(pdf)
                        ? Done(null, "This PDF has no text in it (most likely a scan). Ask the user to look at it, or save it for them with save_attachment.")
                        : Done(pdf, null);
                case AssistantFiles.Kind.Word:
                    return Done(WordText.Read(new MemoryStream(bytes)), null);
                case AssistantFiles.Kind.Sheet:
                    return Done(SheetText.Read(new MemoryStream(bytes)), null);
                case AssistantFiles.Kind.Text:
                    // Mail carries text with Windows line ends (\r\n); the assistant gets plain ones, whichever PC sent it.
                    return Done(TextOf(bytes, picked).ReplaceLineEndings("\n"), null);
                default:
                    return Done(null, $"Ignis can't read {(Path.GetExtension(picked.FileName) is { Length: > 0 } e ? e + " files" : "this kind of file")}. "
                        + "save_attachment can save it into a folder for the user, and create_draft can pass it on.");
            }
        }
        catch (Exception e) when (e is InvalidDataException or System.Xml.XmlException or IOException or InvalidOperationException or ArgumentException or DllNotFoundException)
        {
            AppLog.Write($"Reading the attachment {picked.FileName} for an assistant", e);
            return Done(null, "Ignis couldn't read this file; it may be damaged or locked with a password.");
        }
    }

    /// <summary>
    /// Saves one attachment into a client's folder (or a folder inside it) or into one of the folders assistants may
    /// use. Nothing is written over: a file with the same name gets a number. Programs and scripts are never saved.
    /// </summary>
    public async Task<AttachmentSaved> SaveAttachmentAsync(string id, string? which, string? client, string? folder, CancellationToken cancel = default)
    {
        var (_, _, mime, picked) = await PickAttachmentAsync(id, which, cancel);
        if (AssistantFiles.IsRisky(picked.FileName))
            throw new AssistantException($"{picked.FileName} is a program, script or shortcut, which assistants don't save. Tell the user about it instead.");
        var (target, roots) = SaveFolder(client, folder);
        var bytes = AttachmentBytes(mime, picked.Index);
        RefuseLinks(target, roots);
        Directory.CreateDirectory(target);
        RefuseLinks(target, roots);
        var name = AssistantFiles.FreeName(picked.FileName, n => System.IO.File.Exists(Path.Combine(target, n)) || Directory.Exists(Path.Combine(target, n)));
        var path = Path.Combine(target, name);
        try
        {
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            output.Write(bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new AssistantException($"Couldn't save {name} in {target}: {e.Message}");
        }
        return new AttachmentSaved(path, name, FileSizes.Format(bytes.LongLength), $"Saved as {path}.");
    }

    /// <summary>The files for a draft, read and checked before anything is saved: each one allowed, and together not too big.</summary>
    internal async Task<IReadOnlyList<(string Name, byte[] Data)>> DraftFilesAsync(IReadOnlyList<DraftFile>? wanted, CancellationToken cancel)
    {
        var found = new List<(string Name, byte[] Data)>();
        foreach (var file in wanted ?? [])
        {
            var (name, data) = await DraftFileAsync(file, cancel);
            if (AssistantFiles.IsRisky(name))
                throw new AssistantException($"{name} is a program, script, shortcut or file with macros, which assistants don't attach.");
            found.Add((name, data));
        }
        if (AssistantFiles.TooBig(found.Select(f => f.Data.LongLength)) is { } tooBig)
            throw new AssistantException(tooBig);
        return found;
    }

    private async Task<(string Name, byte[] Data)> DraftFileAsync(DraftFile file, CancellationToken cancel)
    {
        var ways = new[] { file.MailId, file.Document, file.Path, file.Client, file.Text, file.Base64 }.Count(w => w is not null);
        if (ways != 1)
            throw new AssistantException("Each attachment needs exactly one of mail_id, document, path, client, text or base64.");
        if (file.MailId is { } mailId)
        {
            var (_, _, mime, picked) = await PickAttachmentAsync(mailId, file.Attachment, cancel);
            return (picked.FileName, AttachmentBytes(mime, picked.Index));
        }
        if (file.Document is { } number)
            return DocumentFile(number);
        if (file.Path is { } path)
            return PcFile(path);
        if (file.Client is { } client)
        {
            if (string.IsNullOrWhiteSpace(file.File))
                throw new AssistantException("Say which file in the client's folder, with `file`.");
            var folder = ClientFolder(client);
            return PcFile(Path.Combine(folder, file.File.Trim().TrimStart('\\', '/')), folder);
        }
        var name = AssistantFiles.SafeName(file.Name, "");
        if (name.Length == 0)
            throw new AssistantException("A file you make needs a `name`, e.g. Schedule.csv.");
        if (file.Text is { } text)
            return (name, Encoding.UTF8.GetBytes(text));
        try
        {
            return (name, Convert.FromBase64String(file.Base64!.Trim()));
        }
        catch (FormatException)
        {
            throw new AssistantException($"The base64 for {name} isn't valid base64.");
        }
    }

    // A quote or invoice already sent to the client, as Ignis prints it.
    private (string Name, byte[] Data) DocumentFile(string number)
    {
        var wanted = number.Trim();
        var matches = store.List()
            .Where(d => string.Equals(OwnInvoicing.NumberOf(d) ?? d.Document.Number, wanted, StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.Document.Number, wanted, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var stored = matches.Count switch
        {
            0 => throw new AssistantException($"No quote or invoice numbered {wanted}."),
            1 => matches[0],
            _ => matches.FirstOrDefault(d => AssistantFiles.WhyNotAttach(d) is null) ?? matches[0],
        };
        if (AssistantFiles.WhyNotAttach(stored) is { } why)
            throw new AssistantException(why);
        if (files is null)
            throw new AssistantException("PDFs of quotes and invoices can't be made here.");
        var doc = stored.Document;
        var brands = store.GetSetting<Dictionary<string, MailBrand>>("company-brands") ?? [];
        var brand = doc.CompanyId is { Length: > 0 } companyId && brands.TryGetValue(companyId, out var own) ? own
            : store.GetSetting<MailBrand>("mail-brand") ?? new MailBrand();
        var vat = CompanyBilling.VatNumber(store.GetSetting<CompanySettings>("companies") ?? new CompanySettings(), doc.CompanyId, store.GetSetting<DocumentSettings>("documents") ?? new DocumentSettings());
        var sheet = DocumentSheets.Build(stored, brand, ClientDirectory.Find(store.ListClients(), doc.Customer.Name), vat,
            (store.GetSetting<DocumentDesigns>("document-designs") ?? new DocumentDesigns()).For(doc.Kind, doc.CompanyId));
        return (sheet.FileName, files.DocumentPdf(sheet));
    }

    // A file on the PC, only inside the folders assistants may use, and never through a link to somewhere else.
    private (string Name, byte[] Data) PcFile(string path, string? clientFolder = null)
    {
        var typed = path.Trim().Trim('"');
        if (!Path.IsPathFullyQualified(typed))
            throw new AssistantException($"\"{typed}\" isn't a full path, such as C:\\Projects\\Karoo\\Proposal.pdf.");
        var full = Path.GetFullPath(typed);
        var roots = clientFolder is null ? Roots() : [.. Roots(), clientFolder];
        if (!AssistantFiles.IsInside(full, roots) || IsIgnisData(full))
            throw new AssistantException($"{full} isn't in a folder the user lets assistants use (list_file_folders shows them). They can add folders in Ignis, Settings, Claude and ChatGPT.");
        if (!System.IO.File.Exists(full))
            throw new AssistantException($"There is no file {full}.");
        RefuseLinks(full, roots);
        if (Webignite.Core.Backups.BackupRules.MadeAt(Path.GetFileName(full)) is not null)
            throw new AssistantException("That's an Ignis backup, which assistants never attach.");
        var size = new FileInfo(full).Length;
        if (size > AssistantFiles.MostPerMail)
            throw new AssistantException(AssistantFiles.TooBig([size])!);
        try
        {
            return (Path.GetFileName(full), System.IO.File.ReadAllBytes(full));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new AssistantException($"Couldn't read {full}: {e.Message}");
        }
    }

    // Where an attachment is saved: a client's folder (or a folder inside it), or an allowed folder.
    private (string Folder, IReadOnlyList<string> Roots) SaveFolder(string? client, string? folder)
    {
        string target;
        var roots = Roots();
        if (!string.IsNullOrWhiteSpace(client))
        {
            var root = ClientFolder(client);
            roots = [.. roots, root];
            target = string.IsNullOrWhiteSpace(folder) ? root
                : Path.IsPathFullyQualified(folder.Trim()) ? folder.Trim()
                : Path.Combine(root, folder.Trim().TrimStart('\\', '/'));
        }
        else if (!string.IsNullOrWhiteSpace(folder) && Path.IsPathFullyQualified(folder.Trim()))
        {
            target = folder.Trim();
        }
        else
        {
            throw new AssistantException("Say where to save it: a client (their folder), or a full folder path from list_file_folders.");
        }
        var full = Path.GetFullPath(target);
        if (!AssistantFiles.IsInside(full, roots) || IsIgnisData(full))
            throw new AssistantException($"{full} isn't in a folder the user lets assistants use (list_file_folders shows them).");
        return (full, roots);
    }

    // The client's own folder under the main client folder, as the Files page finds it.
    private string ClientFolder(string name)
    {
        var all = store.ListClients();
        var client = ClientDirectory.Find(all, name);
        if (client is null)
        {
            // By the company too, and by part of a name, as the other assistant tools find clients.
            var (found, problem) = Webignite.Core.Assistants.AssistantLookup.Find(all, name, c => c.Id, c => c.Called, "client");
            client = found ?? throw new AssistantException(problem);
        }
        var settings = Files();
        if (!string.IsNullOrWhiteSpace(client.Folder))
            return client.Folder;
        if (ClientFolderPlaces.Root(settings) is not { } root)
            throw new AssistantException("Client folders aren't set up on this PC (Ignis, Files). Use a folder from list_file_folders instead.");
        var match = ClientFolders.For(client, ClientFolderPlaces.Choices(settings));
        return match switch
        {
            { Fit: ClientFolders.Fit.Sure, Folder: { } sure } => sure,
            { Fit: ClientFolders.Fit.Likely, Folder: { } likely } => throw new AssistantException(
                $"{client.Called} has no folder of their own yet; {likely} looks like theirs. Ask the user, or pass that folder's full path."),
            _ => throw new AssistantException($"{client.Called} has no folder under {root} yet. Ask the user where their files go."),
        };
    }

    // Ignis's own folder (its database and key) is never reached, even inside a folder Eddie allowed.
    private static bool IsIgnisData(string path) => AssistantFiles.IsInside(path, [DataPaths.Home()]);

    private FileSettings Files() => store.GetSetting<FileSettings>("files") ?? new FileSettings();

    private IReadOnlyList<string> Roots() =>
        AssistantFiles.Roots(store.GetSetting<AssistantFolders>(AssistantFiles.SettingName) ?? new AssistantFolders(), ClientFolderPlaces.Root(Files()));

    /// <summary>A file or folder reached through a link (a shortcut folder pointing elsewhere) is refused, so a link can't lead outside.</summary>
    private static void RefuseLinks(string path, IReadOnlyList<string> roots)
    {
        for (var at = path; !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
        {
            FileSystemInfo info = Directory.Exists(at) ? new DirectoryInfo(at) : new FileInfo(at);
            if (info.Exists && info.LinkTarget is not null)
                throw new AssistantException($"{at} is a link to somewhere else, which assistants don't follow.");
            if (roots.Any(r => string.Equals(PathRules.OneName(Path.GetFullPath(r)), PathRules.OneName(Path.GetFullPath(at)), PathRules.Case)))
                return;
        }
    }

    private async Task<(MailAccount Account, MailSummary Summary, byte[] Mime, MailAttachment Picked)> PickAttachmentAsync(string id, string? which, CancellationToken cancel)
    {
        var (account, summary) = Find(id);
        var mime = await mail.GetMessageAsync(account, summary.Folder, summary.Uid, cancel);
        var attachments = MailReader.Attachments(MailReader.Parse(mime));
        if (attachments.Count == 0)
            throw new AssistantException("That mail has no attachments.");
        var picked = AssistantFiles.Pick(attachments, which) ?? throw new AssistantException(
            (string.IsNullOrWhiteSpace(which) ? "Say which attachment" : $"No single attachment matches \"{which}\"; say which")
            + ", by name or number: " + string.Join(", ", attachments.Select((a, i) => $"{i + 1}. {a.FileName}")) + ".");
        return (account, summary, mime, picked);
    }

    private static byte[] AttachmentBytes(byte[] mime, int index)
    {
        using var output = new MemoryStream();
        MailReader.SaveAttachment(mime, index, output);
        return output.ToArray();
    }

    // Text files as they are; a forwarded mail or a web page as its words.
    private static string TextOf(byte[] bytes, MailAttachment picked)
    {
        if (picked.ContentType.Equals("message/rfc822", StringComparison.OrdinalIgnoreCase) || picked.FileName.EndsWith(".eml", StringComparison.OrdinalIgnoreCase))
        {
            var message = MimeMessage.Load(new MemoryStream(bytes));
            return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"From: {message.From}\nTo: {message.To}\nDate: {message.Date.ToLocalTime():yyyy-MM-dd HH:mm}\nSubject: {message.Subject}\n\n{MailReader.Text(message)}");
        }
        var text = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true).ReadToEnd();
        return picked.FileName.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || picked.FileName.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)
            || picked.ContentType.Equals("text/html", StringComparison.OrdinalIgnoreCase)
            ? MailHtml.ToText(text) : text;
    }
}
