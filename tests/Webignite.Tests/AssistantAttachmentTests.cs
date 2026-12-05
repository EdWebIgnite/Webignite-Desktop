using System.Security.Cryptography;
using System.Text;
using MimeKit;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Files;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Tests;

/// <summary>Claude and ChatGPT reading attachments, saving them, and putting files on drafts.</summary>
public sealed class AssistantAttachmentTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-").FullName;
    private readonly LocalStore store;
    private readonly AssistantTools tools;
    private readonly string allowed;
    private readonly string clients;
    private readonly string karoo;
    private readonly string elsewhere;

    private static readonly MailAccount Work = new()
    {
        Id = "work", DisplayName = "Eddie", Address = "eddie@webignite.co.za",
        ImapHost = "mail.webignite.co.za", SmtpHost = "smtp.webignite.co.za",
    };

    private const string Mail = "work/50/INBOX";

    private sealed class FakeHelp : IAssistantFileHelp
    {
        public string PdfText(byte[] pdf) => Encoding.ASCII.GetString(pdf).Contains("scan", StringComparison.Ordinal) ? "" : "Quote total R 4 500";
        public (byte[] Data, string ContentType)? FitPicture(byte[] data) => (data, "image/png");
        public byte[] DocumentPdf(DocumentSheet sheet) => Encoding.ASCII.GetBytes("%PDF " + sheet.Number);
    }

    public AssistantAttachmentTests()
    {
        store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        // No password is saved, so nothing here can reach a mail server.
        tools = new AssistantTools(store, new MailService(store, new MemorySecretStore()), files: new FakeHelp());
        allowed = Directory.CreateDirectory(Path.Combine(folder, "Allowed")).FullName;
        clients = Directory.CreateDirectory(Path.Combine(folder, "Clients")).FullName;
        karoo = Directory.CreateDirectory(Path.Combine(clients, "Karoo Coffee Roasters")).FullName;
        elsewhere = Directory.CreateDirectory(Path.Combine(folder, "Private")).FullName;
        store.SetSetting(AssistantFiles.SettingName, new AssistantFolders { Folders = [allowed] });
        store.SetSetting("files", new FileSettings { ClientRoot = clients });
        store.SaveClient(new Client { Id = "k", Name = "Thandi Mokoena", Company = "Karoo Coffee Roasters" });
        Seed();
    }

    [Fact]
    public async Task A_text_attachment_is_read_with_the_warning_that_it_comes_from_outside()
    {
        var read = await tools.ReadAttachmentAsync(Mail, "hours.csv", TestContext.Current.CancellationToken);

        Assert.Equal("Task,Hours\nHome page,4.5", read.About.Text);
        Assert.Equal(AssistantMail.Warning, read.About.Warning);
        Assert.Contains("Proofs and hours", read.About.Mail);
        Assert.Null(read.Picture);
    }

    [Fact]
    public async Task A_PDF_gives_its_text_and_a_scan_says_it_has_none()
    {
        var pdf = await tools.ReadAttachmentAsync(Mail, "Quote.pdf", TestContext.Current.CancellationToken);
        Assert.Equal("Quote total R 4 500", pdf.About.Text);

        var scan = await tools.ReadAttachmentAsync(Mail, "scan.pdf", TestContext.Current.CancellationToken);
        Assert.Null(scan.About.Text);
        Assert.Contains("no text", scan.About.Note);
    }

    [Fact]
    public async Task A_picture_comes_back_to_look_at_and_a_zip_says_it_cannot_be_read()
    {
        var picture = await tools.ReadAttachmentAsync(Mail, "3", TestContext.Current.CancellationToken);
        Assert.Equal("home.png", picture.About.FileName);
        Assert.Equal(Png, picture.Picture);
        Assert.Equal("image/png", picture.PictureType);

        var zip = await tools.ReadAttachmentAsync(Mail, "site.zip", TestContext.Current.CancellationToken);
        Assert.Null(zip.About.Text);
        Assert.Contains("can't read .zip", zip.About.Note);
    }

    [Fact]
    public async Task Naming_no_attachment_on_a_mail_with_several_lists_them()
    {
        var problem = await Assert.ThrowsAsync<AssistantException>(() => tools.ReadAttachmentAsync(Mail, null, TestContext.Current.CancellationToken));
        Assert.Contains("1. hours.csv", problem.Message);
        Assert.Contains("3. home.png", problem.Message);
    }

    [Fact]
    public async Task An_attachment_is_saved_into_the_clients_folder_without_writing_over_anything()
    {
        var first = await tools.SaveAttachmentAsync(Mail, "home.png", "Karoo Coffee Roasters", "Proofs", TestContext.Current.CancellationToken);
        var second = await tools.SaveAttachmentAsync(Mail, "home.png", "karoo coffee roasters", "Proofs", TestContext.Current.CancellationToken);

        Assert.Equal(Path.Combine(karoo, "Proofs", "home.png"), first.Path);
        Assert.Equal(Path.Combine(karoo, "Proofs", "home (2).png"), second.Path);
        Assert.Equal(Png, File.ReadAllBytes(first.Path));
    }

    [Fact]
    public async Task Saving_goes_only_into_allowed_folders_and_never_saves_a_program()
    {
        var saved = await tools.SaveAttachmentAsync(Mail, "hours.csv", null, allowed, TestContext.Current.CancellationToken);
        Assert.Equal(Path.Combine(allowed, "hours.csv"), saved.Path);

        await Assert.ThrowsAsync<AssistantException>(() => tools.SaveAttachmentAsync(Mail, "hours.csv", null, elsewhere, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<AssistantException>(() => tools.SaveAttachmentAsync(Mail, "hours.csv", null, Path.Combine(allowed, "..", "Private"), TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<AssistantException>(() => tools.SaveAttachmentAsync(Mail, "hours.csv", "Karoo Coffee Roasters", "../../Private", TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<AssistantException>(() => tools.SaveAttachmentAsync(Mail, "hours.csv", null, null, TestContext.Current.CancellationToken));
        var program = await Assert.ThrowsAsync<AssistantException>(() => tools.SaveAttachmentAsync(Mail, "update.exe", null, allowed, TestContext.Current.CancellationToken));
        Assert.Contains("program", program.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
        Assert.False(File.Exists(Path.Combine(allowed, "update.exe")));
    }

    [Fact]
    public async Task A_folder_that_links_somewhere_else_is_not_followed()
    {
        var link = Path.Combine(allowed, "Shortcut");
        try
        {
            Directory.CreateSymbolicLink(link, elsewhere);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Windows makes links only with Developer Mode or as administrator.
            Assert.Skip("Links can't be made on this PC: " + e.Message);
        }
        File.WriteAllText(Path.Combine(elsewhere, "bank.csv"), "secret");

        await Assert.ThrowsAsync<AssistantException>(() => tools.SaveAttachmentAsync(Mail, "hours.csv", null, link, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<AssistantException>(() => tools.DraftFilesAsync([new() { Path = Path.Combine(link, "bank.csv") }], TestContext.Current.CancellationToken));
        Assert.Single(Directory.EnumerateFiles(elsewhere));
    }

    [Fact]
    public async Task Files_for_a_draft_come_from_mail_allowed_folders_client_folders_and_the_assistant()
    {
        File.WriteAllText(Path.Combine(allowed, "Terms.txt"), "Terms");
        File.WriteAllText(Path.Combine(karoo, "Brief.txt"), "Brief");

        var files = await tools.DraftFilesAsync(
        [
            new() { MailId = Mail, Attachment = "home.png" },
            new() { Path = Path.Combine(allowed, "Terms.txt") },
            new() { Client = "Karoo Coffee Roasters", File = "Brief.txt" },
            new() { Name = "Schedule.csv", Text = "Day,Task" },
            new() { Name = "Hello.txt", Base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("Hello")) },
        ], TestContext.Current.CancellationToken);

        Assert.Equal(["home.png", "Terms.txt", "Brief.txt", "Schedule.csv", "Hello.txt"], files.Select(f => f.Name));
        Assert.Equal(Png, files[0].Data);
        Assert.Equal("Day,Task", Encoding.UTF8.GetString(files[3].Data));
        Assert.Equal("Hello", Encoding.UTF8.GetString(files[4].Data));
    }

    [Fact]
    public async Task Files_outside_the_allowed_folders_and_programs_are_refused()
    {
        File.WriteAllText(Path.Combine(elsewhere, "bank.csv"), "secret");
        var cancel = TestContext.Current.CancellationToken;

        var outside = await Assert.ThrowsAsync<AssistantException>(() => tools.DraftFilesAsync([new() { Path = Path.Combine(elsewhere, "bank.csv") }], cancel));
        Assert.Contains("isn't in a folder", outside.Message);
        await Assert.ThrowsAsync<AssistantException>(() => tools.DraftFilesAsync([new() { Path = Path.Combine(allowed, "..", "Private", "bank.csv") }], cancel));
        await Assert.ThrowsAsync<AssistantException>(() => tools.DraftFilesAsync([new() { Client = "Karoo Coffee Roasters", File = "../../Private/bank.csv" }], cancel));
        await Assert.ThrowsAsync<AssistantException>(() => tools.DraftFilesAsync([new() { Path = "bank.csv" }], cancel));
        await Assert.ThrowsAsync<AssistantException>(() => tools.DraftFilesAsync([new() { MailId = Mail, Attachment = "update.exe" }], cancel));
        await Assert.ThrowsAsync<AssistantException>(() => tools.DraftFilesAsync([new() { Name = "run.bat", Text = "del *" }], cancel));
        await Assert.ThrowsAsync<AssistantException>(() => tools.DraftFilesAsync([new() { Name = "x.pdf", Base64 = "not base64!" }], cancel));
        await Assert.ThrowsAsync<AssistantException>(() => tools.DraftFilesAsync([new() { Text = "no name" }], cancel));
        await Assert.ThrowsAsync<AssistantException>(() => tools.DraftFilesAsync([new() { Path = Path.Combine(allowed, "a.txt"), Text = "two ways" }], cancel));
    }

    [Fact]
    public async Task All_the_files_on_one_draft_come_to_25_MB_at_most()
    {
        var thirteen = new string('x', 13 * 1024 * 1024);
        var problem = await Assert.ThrowsAsync<AssistantException>(() => tools.DraftFilesAsync(
            [new() { Name = "a.txt", Text = thirteen }, new() { Name = "b.txt", Text = thirteen }], TestContext.Current.CancellationToken));
        Assert.Contains("25", problem.Message);
    }

    [Fact]
    public async Task A_quote_or_invoice_is_attached_only_once_it_has_gone_to_the_client()
    {
        var invoice = Samples.Stored(Samples.Completed(Samples.NewInvoice()) with { Number = "INV-0107" });
        store.Save(invoice);
        var cancel = TestContext.Current.CancellationToken;

        var draft = await Assert.ThrowsAsync<AssistantException>(() => tools.DraftFilesAsync([new() { Document = "INV-0107" }], cancel));
        Assert.Contains("still a draft", draft.Message);
        await Assert.ThrowsAsync<AssistantException>(() => tools.DraftFilesAsync([new() { Document = "INV-9999" }], cancel));

        store.Save(invoice with { Status = DocumentStatus.Issued, Own = new OwnIssue { Number = "INV-0107" } });
        var file = Assert.Single(await tools.DraftFilesAsync([new() { Document = "inv-0107" }], cancel));
        Assert.EndsWith(".pdf", file.Name, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("%PDF INV-0107", Encoding.ASCII.GetString(file.Data));
    }

    [Fact]
    public async Task A_draft_with_a_refused_file_stops_before_anything_is_saved()
    {
        // The mail server can't be reached here, so getting an AssistantException (not a mail error) shows the files
        // were checked before any draft was saved.
        await Assert.ThrowsAsync<AssistantException>(() => tools.CreateDraftAsync("eddie@webignite.co.za", null, false, ["thandi@karoocoffee.co.za"], null,
            "Proofs", "Here they are.", "Claude", [new() { Path = Path.Combine(elsewhere, "bank.csv") }], TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Files_an_assistant_attaches_go_on_the_mail_beside_its_own()
    {
        var mail = new OutgoingMail { AccountId = "work", Subject = "Proofs", Body = "Here they are." };
        var message = MailComposer.Build(mail, Work, files: [("Schedule.csv", Encoding.UTF8.GetBytes("Day,Task")), ("home.png", Png)]);

        Assert.Equal(["Schedule.csv", "home.png"], MailReader.Attachments(message).Select(a => a.FileName));
    }

    [Fact]
    public void The_folder_list_names_the_chosen_folders_and_the_client_folder()
    {
        var list = tools.ListFileFolders();
        Assert.Equal([allowed, clients], list.Folders);
    }

    // A 1x1 PNG.
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgYGD4DwABBAEAwS2OUAAAAABJRU5ErkJggg==");

    private void Seed()
    {
        store.SaveMailAccount(Work);
        store.SaveMailFolder(new MailFolder { AccountId = "work", Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox });
        store.SaveMailSummaries([new MailSummary
        {
            AccountId = "work", Folder = "INBOX", Uid = 50, Date = DateTimeOffset.Now, Subject = "Proofs and hours",
            From = new("Thandi", "thandi@karoocoffee.co.za"), HasAttachments = true,
        }]);
        var message = new MimeMessage { Subject = "Proofs and hours", MessageId = "proofs@karoocoffee.co.za" };
        message.From.Add(new MailboxAddress("Thandi", "thandi@karoocoffee.co.za"));
        message.To.Add(new MailboxAddress(null, "eddie@webignite.co.za"));
        var body = new BodyBuilder { TextBody = "Morning Eddie, proofs and hours attached." };
        // Windows line ends, as most mail carries them: the assistant still reads plain ones.
        // Base64 keeps the bytes as they are on any PC, line ends included.
        ((MimePart)body.Attachments.Add("hours.csv", Encoding.UTF8.GetBytes("Task,Hours\r\nHome page,4.5"), new ContentType("text", "csv")))
            .ContentTransferEncoding = ContentEncoding.Base64;
        body.Attachments.Add("Quote.pdf", Encoding.ASCII.GetBytes("%PDF quote"), new ContentType("application", "pdf"));
        body.Attachments.Add("home.png", Png, new ContentType("image", "png"));
        body.Attachments.Add("scan.pdf", Encoding.ASCII.GetBytes("%PDF scan"), new ContentType("application", "pdf"));
        body.Attachments.Add("site.zip", [1, 2, 3], new ContentType("application", "zip"));
        body.Attachments.Add("update.exe", [4, 5, 6], new ContentType("application", "octet-stream"));
        message.Body = body.ToMessageBody();
        store.SaveMailBody("work", "INBOX", 50, MailComposer.ToBytes(message));
    }

    public void Dispose()
    {
        store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }
}
