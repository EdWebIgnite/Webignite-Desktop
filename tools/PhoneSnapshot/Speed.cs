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
        failed += Fingers(window);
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

        // On a list long enough to scroll, with a finger rather than a mouse: a finger going up scrolls it, and a mail
        // swiped along a thumb's arc stays the swipe's although the finger drifts up, where the list could scroll too.
        static int Fingers(Window window)
        {
            var wrong = 0;
            var scroll = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.IsEffectivelyVisible && s.Extent.Height > 3000);
            var row = window.GetVisualDescendants().OfType<Webignite.Phone.Controls.SwipeRow>().Where(r => r.IsEffectivelyVisible)
                .OrderBy(r => r.TranslatePoint(default, window)?.Y).ElementAt(3);
            var grab = row.TranslatePoint(new Point(60, row.Bounds.Height / 2), window) ?? default;

            // As a real finger does it: many small movements, straight up or at a slant, often with a little hook
            // sideways as the thumb lands. One big movement says at once that it's a scroll, which hides a list that
            // doesn't scroll for a slow finger.
            foreach (var (across, each, hook) in new[] { (0.0, 1.5, 0), (0.5, 1.5, 0), (0.8, 1.5, 5), (0.2, 1.5, 9), (0.5, 6.0, 5), (0.5, 6.0, 9) })
            {
                var slow = window.TouchBegin(grab);
                for (var side = 1; side <= hook; side++)
                {
                    window.TouchMove(slow, new Point(grab.X + side, grab.Y));
                    Pump();
                }
                for (var up = each; up <= 150; up += each)
                {
                    Thread.Sleep(2);
                    window.TouchMove(slow, new Point(grab.X + hook + up * across, grab.Y - up));
                    Pump();
                }
                var went = scroll.Offset.Y;
                Thread.Sleep(220);
                window.TouchEnd(slow, new Point(grab.X + hook + 150 * across, grab.Y - 150));
                Pump();
                Say($"A slow finger scrolls the list (slant {across}, {each} at a time, landing {hook} sideways): it went {went:0}", went > 110);
                scroll.Offset = default;
                Pump();
            }

            var finger = window.TouchBegin(grab);
            for (var step = 1; step <= 10; step++)
            {
                Thread.Sleep(12);
                window.TouchMove(finger, new Point(grab.X + step, grab.Y - step * 20));
                Pump();
            }
            Thread.Sleep(250);
            window.TouchEnd(finger, new Point(grab.X + 10, grab.Y - 200));
            Pump();
            var scrolled = scroll.Offset.Y;
            Say("A finger going up the list scrolls it", scrolled > 150 && row.Child?.RenderTransform?.Value.M31 is null or 0);

            row = window.GetVisualDescendants().OfType<Webignite.Phone.Controls.SwipeRow>().Where(r => r.IsEffectivelyVisible)
                .OrderBy(r => r.TranslatePoint(default, window)?.Y).ElementAt(3);
            grab = row.TranslatePoint(new Point(60, row.Bounds.Height / 2), window) ?? default;
            var (swiped, was, furthest) = (0, row.SwipedRight, 0.0);
            row.SwipedRight = new CommunityToolkit.Mvvm.Input.RelayCommand<object?>(_ => swiped++);
            finger = window.TouchBegin(grab);
            for (var step = 1; step <= 8; step++)
            {
                Thread.Sleep(12);
                window.TouchMove(finger, new Point(grab.X + step * 20, grab.Y - step * 9));
                Pump();
                furthest = Math.Max(furthest, row.Child?.RenderTransform?.Value.M31 ?? 0);
            }
            Thread.Sleep(250);
            window.TouchEnd(finger, new Point(grab.X + 160, grab.Y - 72));
            for (var wait = 0; wait < 40; wait++)
            {
                Thread.Sleep(10);
                Pump();
            }
            row.SwipedRight = was;
            Say("A mail swiped with a finger that drifts up is swiped, and the list stays where it was",
                swiped == 1 && furthest > 120 && Math.Abs(scroll.Offset.Y - scrolled) < 1);
            scroll.Offset = default;
            Pump();
            return wrong;

            void Say(string what, bool right)
            {
                if (right)
                    return;
                Console.WriteLine("FAIL " + what);
                wrong++;
            }
        }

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
