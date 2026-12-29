using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Phone;
using Webignite.Phone.ViewModels;

/// <summary>
/// How long the phone app keeps the thread that draws the screen busy, with a full phone: two mailboxes of 300 mails,
/// 150 clients and 400 invoices. While that thread is busy nothing moves and no tap is felt, so the longest stretch is
/// what makes an app feel slow. Times are this computer's; a phone takes several times as long. Run with
/// <c>dotnet run --project tools/PhoneSnapshot -c Release -- speed</c>.
/// </summary>
internal static class Speed
{
    /// <summary>The most controls the inbox may have on the screen: only the mails in view, however many there are.</summary>
    private const int MostControls = 900;

    public static int Run(PhoneShell shell, Window window, IPhone phone)
    {
        var store = shell.Services.Store;
        var now = DateTimeOffset.Now;
        var accounts = new List<MailAccount>();
        foreach (var address in (string[])["eddie@webignite.example", "accounts@webignite.example"])
        {
            var account = store.SaveMailAccount(new MailAccount
            {
                Id = Guid.NewGuid().ToString("N"), DisplayName = "Eddie", Address = address,
                ImapHost = "127.0.0.1", ImapPort = 1, SmtpHost = "127.0.0.1", SmtpPort = 1,
            });
            accounts.Add(account);
            phone.Secrets.Write(Webignite.Mail.MailService.SecretName(account), "pw");
            store.SaveMailFolder(new MailFolder { AccountId = account.Id, Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox });
            store.SaveMailSummaries(Enumerable.Range(1, 300).Select(i => Mail(account, (uint)i, now.AddMinutes(-i * 37))));
            for (var i = 1u; i <= 12; i++)
                store.SaveMailBody(account.Id, "INBOX", i, Encoding.UTF8.GetBytes(
                    "From: Leah Green <leah@greenway.example>\r\nTo: eddie@webignite.example\r\nSubject: Mail\r\nMIME-Version: 1.0\r\n" +
                    "Content-Type: text/html; charset=utf-8\r\n\r\n<html><body>" + string.Concat(Enumerable.Repeat("<table><tr><td style=\"padding:4px\">Hi Eddie, the form on the contact page sends nothing.</td></tr></table>", 400)) + "</body></html>"));
        }
        var today = DateOnly.FromDateTime(DateTime.Now);
        for (var i = 0; i < 150; i++)
            store.SaveClient(new Client { Id = "c" + i, Name = "Client " + i.ToString("000", CultureInfo.InvariantCulture), ContactPerson = "Thandi Mokoena", Email = "a@b.example" });
        for (var i = 0; i < 400; i++)
            store.Save(new StoredDocument
            {
                Id = StoredDocument.NewId(), Status = DocumentStatus.InXero,
                Xero = new XeroLink { Id = Guid.NewGuid().ToString(), Number = "INV-" + i, Status = XeroStatuses.Authorised, AmountDue = 100, Checked = now },
                Document = new Document
                {
                    Kind = DocumentKind.Invoice, Origin = DocumentOrigin.New, Customer = new Customer { Name = "Client " + (i % 150).ToString("000", CultureInfo.InvariantCulture) },
                    Date = today.AddDays(-i), DueOrExpiryDate = today.AddDays(14 - i), Subtotal = 100, Total = 100,
                    Lines = [new Line { Description = "Website care", Quantity = 1, UnitPrice = 100 }],
                },
            });
        phone.Secrets.Write("webignite-sync-refresh", "stand-in");
        store.SetSetting("sync", new Webignite.Services.SyncState { LastSynced = DateTimeOffset.UtcNow, Me = "me" });

        var failed = 0;
        Console.WriteLine($"{"",-44}{"longest",10}{"in all",10}   (milliseconds the screen is held up)");
        Time("The very first screen (compiling included)", () => shell.Start());
        var controls = window.GetVisualDescendants().Count();
        Console.WriteLine($"{"Controls on the screen for 600 mails",-44}{controls,10}");
        if (controls > MostControls)
        {
            Console.WriteLine($"FAIL Every mail has its controls, not only the ones in view (at most {MostControls}).");
            failed++;
        }
        for (var round = 0; round < 3; round++)
        {
            var quiet = round < 2;
            var list = (MailListViewModel)shell.Current!;
            Time("Open a mail", () => list.OpenCommand.Execute(list.Mail[round]), quiet);
            Time("Back to the list", () => shell.Back(), quiet);
            Time("New mail comes in", () =>
            {
                store.SaveMailSummaries([Mail(accounts[0], (uint)(1000 + round), DateTimeOffset.Now)]);
                list.RefreshCommand.Execute(null);
            }, quiet);
            var scroll = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.IsEffectivelyVisible && s.Extent.Height > 3000);
            // Some 50 points a frame is a quick flick.
            Steps("Flick 200 frames down the list", [.. Enumerable.Range(1, 200).Select(i => (Action)(() =>
            {
                scroll.Offset = new Vector(0, i * 50);
                Pump();
            })), () => scroll.Offset = default], quiet);
            Time("Clients", () => shell.ShowClientsCommand.Execute(null), quiet);
            Time("Billing", () => shell.ShowBillingCommand.Execute(null), quiet);
            Time("Back to Mail", () => shell.ShowMailCommand.Execute(null), quiet);
        }
        return failed;

        void Time(string what, Action act, bool quiet = false) => Steps(what, [act], quiet);

        void Steps(string what, IReadOnlyList<Action> acts, bool quiet)
        {
            var longest = 0.0;
            var all = 0.0;
            void Step(Action step)
            {
                var watch = Stopwatch.StartNew();
                step();
                var took = watch.Elapsed.TotalMilliseconds;
                longest = Math.Max(longest, took);
                all += took;
            }
            foreach (var act in acts)
                Step(act);
            for (var idle = 0; idle < 12;)
            {
                Step(Pump);
                idle = shell.Current?.IsBusy == true ? 0 : idle + 1;
                Thread.Sleep(8);
            }
            if (!quiet)
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{what,-44}{longest,10:0.0}{all,10:0.0}"));
        }
    }

    private static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private static MailSummary Mail(MailAccount account, uint uid, DateTimeOffset at) => new()
    {
        AccountId = account.Id, Folder = "INBOX", Uid = uid, Date = at, Seen = uid % 4 != 0, HasAttachments = uid % 5 == 0,
        From = new MailPerson("Leah Green " + uid, "leah@greenway.example"), To = [new MailPerson("Eddie", account.Address)],
        Subject = "Contact form broken, mail number " + uid,
        Preview = "Hi Eddie, the form on the contact page sends nothing since yesterday. I've tried it on my phone and on the PC.",
    };
}
