using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Phone;
using Webignite.Phone.ViewModels;
using Webignite.Phone.Views;

// Ignis on the phone, each screen drawn at a phone's size (412 by 860, as most Android phones report) with a
// stand-in phone. No network is used: the mail server is one nothing listens on.
var output = args.Length > 0 ? args[0] : "phone-screens";
Directory.CreateDirectory(output);
var failures = 0;

AppBuilder.Configure<PhoneApp>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();

using var phone = new StandInPhone();
var shell = new PhoneShell(new PhoneServices(phone));
var window = new Window { Width = 412, Height = 860, Content = new ShellView { DataContext = shell } };
window.Show();

shell.Start();
Settle();
Check("With no mailbox, the phone opens on the welcome screen", shell.Current is WelcomeViewModel);
Save("welcome");

var scan = new ScanMailboxViewModel(shell);
shell.Go(scan);
Save("scan");
var account = Mailbox("eddie@webignite.co.za", "Eddie, Webignite");
var made = MailboxTransfer.Make(account, "pw", DateTimeOffset.Now);
phone.NextScan = made.Payload;
Wait(scan.Scan());
scan.Code = "K7QM-2XP";
Check("Scanned, the screen asks for the code", scan.HasScanned);
Save("scan-code");
shell.Back();

var typed = new TypeMailboxViewModel(shell);
shell.Go(typed);
typed.Address = "eddie@webignite.co.za";
typed.DisplayName = "Eddie, Webignite";
typed.ShowServers = true;
Check("The servers are filled in from the address", typed.ImapHost.Length > 0 && typed.SmtpHost.Length > 0);
Save("type-mailbox");

var seeded = Seed();
shell.ShowFolder(seeded, "INBOX");
var list = (MailListViewModel)shell.Current!;
while (list.IsBusy)
    Settle();
list.Message = "";
list.MessageIsProblem = false;
Settle();
Check("The inbox lists the mail kept on the phone, newest first", list.Mail.Count == 6 && list.Mail[0].Summary.Uid == 46);
Check("Unread mail is marked", list.Mail.Count(m => m.Unread) == 2);
Save("inbox");

list.Message = "Couldn't reach mail.webignite.co.za. Check that the phone is online.";
list.MessageIsProblem = true;
Save("inbox-offline");
list.Message = "";
list.MessageIsProblem = false;

shell.OpenMailboxesCommand.Execute(null);
Settle();
Check("Mailboxes lists both mailboxes", shell.Current is MailboxesViewModel { Mailboxes.Count: 2 });
Save("mailboxes");
shell.Back();

list.OpenCommand.Execute(list.Mail.First(m => m.Summary.Uid == 45));
var reader = (ReaderViewModel)shell.Current!;
while (reader.IsBusy || reader.Html is null)
    Settle();
Check("The mail opens from what the phone keeps", reader.Html.Contains("contact page", StringComparison.Ordinal));
Check("Its attachment is listed", reader.Attachments.Count == 1);
Save("reader");
shell.Back();

phone.CanLock = true;
shell.LockNow();
Settle();
Save("locked");

Console.WriteLine(failures == 0 ? "All phone checks passed." : $"{failures} phone check(s) failed.");
return failures == 0 ? 0 : 1;

void Check(string what, bool ok)
{
    Console.WriteLine((ok ? "OK   " : "FAIL ") + what);
    if (!ok)
        failures++;
}

void Settle()
{
    for (var i = 0; i < 5; i++)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(15);
    }
}

void Wait(Task task)
{
    while (!task.IsCompleted)
        Settle();
    task.GetAwaiter().GetResult();
    Settle();
}

void Save(string name)
{
    Settle();
    using var frame = window.CaptureRenderedFrame();
    using var file = File.Create(Path.Combine(output, "phone-" + name + ".png"));
    frame?.Save(file, new PngBitmapEncoderOptions());
    Console.WriteLine("Saved phone-" + name);
}

static MailAccount Mailbox(string address, string name) => new()
{
    Id = Guid.NewGuid().ToString("N"),
    DisplayName = name,
    Address = address,
    ImapHost = "127.0.0.1",
    ImapPort = 1,
    SmtpHost = "127.0.0.1",
    SmtpPort = 1,
};

MailAccount Seed()
{
    var store = shell.Services.Store;
    var work = store.SaveMailAccount(Mailbox("eddie@webignite.co.za", "Eddie, Webignite"));
    var accounts = store.SaveMailAccount(Mailbox("accounts@webignite.co.za", "Webignite Accounts"));
    phone.Secrets.Write(Webignite.Mail.MailService.SecretName(work), "pw");
    store.SaveMailFolder(new MailFolder { AccountId = work.Id, Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox, Unread = 2 });
    store.SaveMailFolder(new MailFolder { AccountId = work.Id, Path = "INBOX/Clients", Name = "Clients" });
    store.SaveMailFolder(new MailFolder { AccountId = work.Id, Path = "INBOX/Supplier invoices", Name = "Supplier invoices" });
    store.SaveMailFolder(new MailFolder { AccountId = work.Id, Path = "Sent", Name = "Sent", Role = FolderRole.Sent });
    store.SaveMailFolder(new MailFolder { AccountId = work.Id, Path = "Drafts", Name = "Drafts", Role = FolderRole.Drafts });
    store.SaveMailFolder(new MailFolder { AccountId = accounts.Id, Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox, Unread = 1 });
    store.SaveMailFolder(new MailFolder { AccountId = accounts.Id, Path = "Sent", Name = "Sent", Role = FolderRole.Sent });
    var now = DateTimeOffset.Now;
    MailSummary Mail(uint uid, TimeSpan ago, string name, string address, string subject, string preview, bool seen, bool attached = false) => new()
    {
        AccountId = work.Id, Folder = "INBOX", Uid = uid, Date = now - ago, From = new MailPerson(name, address),
        To = [new MailPerson("Eddie", "eddie@webignite.co.za")], Subject = subject, Preview = preview, Seen = seen, HasAttachments = attached,
    };
    store.SaveMailSummaries([
        Mail(46, TimeSpan.FromMinutes(12), "Lucy Fairfield", "lucy@fairfieldphysio.co.za", "Bookings page", "Morning Eddie, could we add the Saturday slots to the bookings page before the holidays?", false),
        Mail(45, TimeSpan.FromHours(2), "Leah Green", "leah@greenway.co.za", "Contact form broken", "Hi Eddie, the form on the contact page sends nothing since yesterday. Screenshot attached.", false, attached: true),
        Mail(44, TimeSpan.FromHours(6), "Kendal Coffee Roasters", "accounts@kendalcoffee.co.za", "Re: Invoice INV-0107", "Thanks, paid this morning. Proof of payment attached.", true, attached: true),
        Mail(43, TimeSpan.FromDays(1.2), "xneelo", "noreply@xneelo.co.za", "Your domain renews in 30 days", "webignite.co.za renews on 9 January 2027.", true),
        Mail(42, TimeSpan.FromDays(3), "Bramley Builders", "pieter@bramleybuilders.co.za", "Photos for the new site", "Hi Eddie, here are the photos from the Sandton job.", true, attached: true),
        Mail(41, TimeSpan.FromDays(40), "Fairfield Physio", "admin@fairfieldphysio.co.za", "Monthly SEO report", "Thanks for the report, all looks good.", true),
    ]);
    var mime = "From: Leah Green <leah@greenway.co.za>\r\nTo: Eddie <eddie@webignite.co.za>\r\nSubject: Contact form broken\r\n" +
        "MIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=\"b\"\r\n\r\n--b\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n" +
        "Hi Eddie,\r\n\r\nThe form on the contact page sends nothing since yesterday. I've tried it on my phone and the PC.\r\n\r\n" +
        "Screenshot attached.\r\n\r\nThanks,\r\nLeah\r\n--b\r\nContent-Type: image/png; name=\"form.png\"\r\nContent-Disposition: attachment; filename=\"form.png\"\r\n" +
        "Content-Transfer-Encoding: base64\r\n\r\n" + Convert.ToBase64String(new byte[2400]) + "\r\n--b--\r\n";
    store.SaveMailBody(work.Id, "INBOX", 45, Encoding.UTF8.GetBytes(mime));
    return work;
}

/// <summary>A phone for the pictures: a throwaway folder and passwords kept in memory.</summary>
internal sealed class StandInPhone : IPhone, IDisposable
{
    private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
    public string DataFolder { get; } = Path.Combine(Path.GetTempPath(), "ignis-phone-shots-" + Guid.NewGuid().ToString("N"));
    public ISecretStore Secrets { get; } = new MemorySecretStore();
    public bool CanLock { get; set; }
    public string? NextScan { get; set; }
    public byte[] VaultKey() => key;
    public Task<bool> UnlockAsync() => new TaskCompletionSource<bool>().Task;
    public Task<string?> ScanQrAsync() => Task.FromResult(NextScan);
    public IMailViewer NewMailViewer() => throw new NotSupportedException();
    public void OpenLink(Uri link) { }
    public void Dispose()
    {
        try
        {
            Directory.Delete(DataFolder, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
