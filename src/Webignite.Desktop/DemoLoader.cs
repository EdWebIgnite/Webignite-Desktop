using System.Globalization;
using System.Text;
using Webignite.Core.Demo;
using Webignite.Core.Mail;

namespace Webignite.Desktop;

/// <summary>
/// Puts the demo (<see cref="DemoData"/>) into an empty data folder. Only ever run against the demo's own folder,
/// when it has nothing in it yet, so real data can't be added to by mistake.
/// </summary>
public static class DemoLoader
{
    /// <summary>Sam's inbox, which the assistant looks after.</summary>
    public const string MailAccountId = DemoData.SamMailbox;

    /// <summary>Alex Mercer Books' office mailbox.</summary>
    public const string BooksAccountId = DemoData.BooksMailbox;

    /// <summary>Whether there's nothing in the store yet: no clients, quotes, invoices or mailboxes.</summary>
    public static bool IsEmpty(AppServices services) =>
        services.Store.ListClients().Count == 0 && services.Store.ListMailAccounts().Count == 0
        && services.Store.List(Core.Documents.DocumentKind.Invoice).Count == 0 && services.Store.List(Core.Documents.DocumentKind.Quote).Count == 0;

    /// <summary>Loads the demo when this is the demo's folder and it is still empty. Says whether it loaded.</summary>
    public static bool LoadIfEmpty(AppServices services, DateOnly today)
    {
        if (!services.IsDemo || !IsEmpty(services))
            return false;
        Load(services, DemoData.Build(today));
        return true;
    }

    /// <summary>
    /// Loads the made-up South African web studio (<see cref="StudioDemo"/>) the demo walkthrough plays on, with the
    /// PA demo's own setup (companies, cards, trips, the family) put back to a plain business. Only into an empty
    /// demo folder, as <see cref="Load"/>.
    /// </summary>
    public static void LoadStudio(AppServices services, DateOnly today, DateTimeOffset now)
    {
        Load(services, StudioDemo.Build(today, now));
        var store = services.Store;
        services.Settings.Companies = new Core.People.CompanySettings();
        services.Settings.Cards = new Core.Finance.CardSettings();
        services.Settings.Shops = new Core.Finance.ShopSettings();
        services.Settings.Bank = new Core.Finance.BankSettings();
        services.Settings.Trips = [];
        services.Settings.Family = [];
        services.Settings.KitLists = [];
        services.Settings.TravelProfiles = [];
        services.Settings.ColourCoding = new Core.Layout.ColourCodingSettings { Tags = new Dictionary<string, string> { ["design"] = "#5B4B8A", ["content"] = "#F2B84B", ["seo"] = "#4FB3BF", ["launch"] = "#C8553D" } };
        services.Settings.Diaries = new Core.Calendar.DiarySettings { Calendars = [new("work", "Work", "#586BA4"), new("team", "Team", "#2A9D8F")] };
        services.Settings.Team = new Core.Projects.TeamSettings
        {
            Me = new Core.Projects.Teammate { Id = "me", Name = "Nadia" },
            Partner = new Core.Projects.Teammate { Id = "partner", Name = "Ruan" },
        };
        services.Settings.MailCategories = [.. Core.Mail.Triage.BuiltIn.Where(g => g.Keyword != Core.Mail.Triage.Family).Select(g => new Core.Mail.MailCategory(g.Keyword, g.Name, g.Colour))];
        store.SetSetting("assistant-proposals", new List<Core.Assistants.AssistantProposal>());
        if (store.ListMailAccounts().FirstOrDefault(a => a.Id == DemoData.SamMailbox) is { } studio)
            store.SaveMailAccount(studio with
            {
                DisplayName = "Webignite", Address = "hello@webignite.example", ImapHost = "imap.webignite.example", SmtpHost = "smtp.webignite.example", Signature = "Nadia\nWebignite",
            });
        if (store.ListMailAccounts().FirstOrDefault(a => a.Id == DemoData.BooksMailbox) is { } accounts)
            store.SaveMailAccount(accounts with
            {
                DisplayName = "Webignite accounts", Address = "accounts@webignite.example", ImapHost = "imap.webignite.example", SmtpHost = "smtp.webignite.example", Signature = "Accounts\nWebignite",
            });
        services.Settings.MorningSweep = services.Settings.MorningSweep with { On = false };
        services.Settings.FridayReconcile = services.Settings.FridayReconcile with { On = false };
        services.Settings.MonthEnd = services.Settings.MonthEnd with { On = false };
        services.Settings.Morning = new Core.Alerts.MorningResult();
        services.Settings.Friday = new Core.Alerts.FridayResult();
        services.Settings.MonthEndResult = new Core.Alerts.MonthEndResult();
        services.Settings.MorningLastRun = null;
        services.Settings.FridayLastRun = null;
        services.Settings.MonthEndLast = null;
        services.Settings.WhatsNewSeen = Core.WhatsNew.Newest.Id;
    }

    public static void Load(AppServices services, DemoSet demo)
    {
        var store = services.Store;
        foreach (var client in demo.Clients)
            store.SaveClient(client);
        foreach (var person in demo.Contacts)
            store.SaveContact(person);
        foreach (var document in demo.Documents)
            store.Save(document);
        foreach (var entry in demo.Received)
            store.SaveEntry(entry);
        foreach (var spend in demo.Spends)
        {
            var entry = spend.Entry;
            if (spend.HasReceipt)
                entry = entry with { Receipt = services.Receipts.Keep(entry.Id, $"Receipt {entry.Party}.txt", Encoding.UTF8.GetBytes(ReceiptText(spend))) };
            store.SaveEntry(entry);
        }
        foreach (var bill in demo.Bills)
            store.SaveSupplierBill(bill with { Receipt = services.Receipts.Keep(bill.Id, $"{bill.Supplier} {bill.Number}.txt", Encoding.UTF8.GetBytes(BillText(bill))) });
        foreach (var calendarEvent in demo.Events)
            store.SaveEvent(calendarEvent);
        services.Settings.Diaries = DemoData.DiarySetup;
        services.Settings.Team = services.Team() with { People = DemoData.People };
        services.Settings.ColourCoding = DemoData.ColourCoding;
        services.Settings.Companies = DemoData.Companies;
        services.Settings.Cards = DemoData.CardSetup;
        services.Settings.Shops = DemoData.ShopSetup;
        services.Settings.Bank = DemoData.BankSetup;
        services.Settings.Trips = demo.Trips;
        services.Settings.Family = demo.Family;
        services.Settings.KitLists = demo.KitLists;
        services.Settings.TravelProfiles = demo.Profiles;
        // Numbers go to the password store; the demo's is in memory only (AppServices.ForDemo).
        if (services.IsDemo)
            foreach (var (name, number) in DemoData.ProfileNumbers)
                services.Secrets.Write(name, number);
        var renewals = demo.Renewals.ToList();
        foreach (var profile in demo.Profiles)
            renewals = [.. Webignite.Core.Travel.TravelProfiles.WithPassport(renewals, profile, DateTimeOffset.UtcNow)];
        foreach (var renewal in renewals)
            store.SaveRenewal(renewal);
        // Three things Claude and ChatGPT prepared, waiting on Overview for Confirm or Decline.
        var now = DateTimeOffset.UtcNow;
        services.Store.SetSetting("assistant-proposals", Proposals(demo, now));
        foreach (var project in demo.Projects)
            services.Projects.Add(project);
        // Board columns: made through the projects so they are stamped as usual, then the tasks put under them.
        var headings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var heading in demo.Headings)
            if (services.Projects.AddHeading(heading.ProjectId, heading.Name).Saved is { } saved)
                headings[heading.Id] = saved.Id;
        foreach (var task in demo.Tasks)
            services.Projects.AddTask(task with { HeadingId = task.HeadingId is { } h && headings.TryGetValue(h, out var id) ? id : null });
        foreach (var todo in demo.Todos)
            store.SaveTask(todo);
        foreach (var retainer in demo.Retainers)
            store.SaveRetainer(retainer);
        foreach (var recurring in demo.Recurring)
            store.SaveRecurring(recurring);
        foreach (var notebook in demo.Notebooks)
            store.SaveNotebook(notebook);
        foreach (var note in demo.Notes)
            store.SaveNote(note, NoteHtml(note.Text));
        LoadFiles(services, demo.Files);
        LoadMail(services, demo.Mail, demo.Sent);
        // Times offered to Megan for the sales playbook call yesterday, which she has answered: Find a time shows Book this.
        var options = Webignite.Core.Calendar.FindTime.Find(new Webignite.Core.Calendar.FindTimeAsk
        {
            Diaries = ["sam"], Minutes = 30, From = DateOnly.FromDateTime(DateTime.Today).AddDays(1), To = DateOnly.FromDateTime(DateTime.Today).AddDays(10), Count = 3,
            DayStarts = MeetingRequests.DayStarts, DayEnds = MeetingRequests.DayEnds,
        }, demo.Events);
        services.Settings.FindTimeOffers =
        [
            new Webignite.Core.Calendar.FindTimeOffer
            {
                Id = "demo-offer-playbook", Title = "Sales playbook call", Subject = "Sales playbook call", ToName = "Megan Doyle", ToAddress = "megan@harbourlanecoffee.example",
                Diaries = ["sam"], Attendees = ["megan@harbourlanecoffee.example"], Options = options, Made = now.AddDays(-1),
            },
        ];
        // The morning sweep as if it ran at 08:00 today, so My day opens on Your morning.
        var today = DateOnly.FromDateTime(DateTime.Today);
        var eight = today.ToDateTime(new TimeOnly(8, 0));
        services.MorningSweep.SeedDemo(new DateTimeOffset(eight, TimeZoneInfo.Local.GetUtcOffset(eight)));
        // The Friday reconcile as if it ran at 15:00 on the last Friday (today on a Friday), so My day shows its card.
        var three = today.AddDays(-DemoData.ReconcileDaysAgo(today)).ToDateTime(new TimeOnly(15, 0));
        services.FridayReconcile.SeedDemo(new DateTimeOffset(three, TimeZoneInfo.Local.GetUtcOffset(three)));
        // Each company card's statement as if brought in, then the month-end as if it ran at 09:00 today, so My day shows its card.
        var month = DemoData.MonthEndMonth(today);
        foreach (var card in DemoData.CardSetup.Cards.Where(c => c.CompanyId is not null))
        {
            var spends = demo.Spends.Where(s => s.Entry.CardId == card.Id && s.Entry.Date >= month && s.Entry.Date < month.AddMonths(1)).Select(s => s.Entry).ToList();
            if (spends.Count > 0)
                CardStatementKeeping.Keep(services, card, "Statement " + Webignite.Core.Alerts.MonthEnd.ShowLast(month) + ".csv", StatementText(spends),
                    [.. spends.Select(s => new Webignite.Core.Finance.BankLine(s.Date, -s.Amount, s.AsOnStatement ?? "", s.Id))]);
        }
        var nine = today.ToDateTime(new TimeOnly(9, 0));
        services.MonthEnd.SeedDemo(new DateTimeOffset(nine, TimeZoneInfo.Local.GetUtcOffset(nine)), month);
    }

    private static string BillText(Webignite.Core.Finance.SupplierBill bill) => string.Create(CultureInfo.InvariantCulture,
        $"Demo bill\n{bill.Supplier}\n{bill.Number}\n{bill.Date:yyyy-MM-dd}\nGBP {bill.Total:0.00}\n{bill.Description}\n");

    // A made-up card statement: the bank's words in upper case, as statements write them (the text kept at import
    // when a bank rule renamed the spend).
    private static string StatementText(IEnumerable<Webignite.Core.Finance.MoneyEntry> spends) =>
        "Date,Description,Amount\n" + string.Concat(spends.Select(s => string.Create(CultureInfo.InvariantCulture,
            $"{s.Date:yyyy-MM-dd},\"{(s.AsOnStatement ?? "").ToUpperInvariant()}\",-{s.Amount:0.00}\n")));

    private static string ReceiptText(DemoSpend spend) => string.Create(CultureInfo.InvariantCulture,
        $"Demo receipt\n{spend.Entry.Party}\n{spend.Entry.Date:yyyy-MM-dd}\nGBP {spend.Entry.Amount:0.00}\nPaid with: {spend.Card}\n");

    // Two made-up mailboxes, Sam's inbox and Alex Mercer Books' office, with the demo mail in their inboxes, sorted
    // into the triage groups, and what the assistant sent from each.
    private static void LoadMail(AppServices services, IReadOnlyList<DemoMail> mail, IReadOnlyList<DemoSentMail> sent)
    {
        var store = services.Store;
        var created = DateTimeOffset.Now;
        var boxes = new[]
        {
            (Id: MailAccountId, Name: "Sam Mercer's inbox", Address: DemoData.SamMailboxAddress, Host: "mercersales.example",
                Signature: DemoData.Me + "\nPA to Sam Mercer, Mercer Sales Systems Ltd", Owner: new MailPerson(DemoData.Sam, DemoData.SamEmail)),
            (Id: BooksAccountId, Name: "Alex Mercer Books", Address: DemoData.BooksMailboxAddress, Host: "alexmercerbooks.example",
                Signature: DemoData.Me + "\nfor Alex Mercer, Alex Mercer Books Ltd", Owner: new MailPerson(DemoData.Alex, DemoData.AlexEmail)),
        };
        services.Settings.MailCategories = [.. DemoData.MailGroups.Select(g => new MailCategory(g.Keyword, g.Name, g.Colour))];
        var summaries = new List<MailSummary>();
        foreach (var (box, index) in boxes.Select((b, i) => (b, i)))
        {
            var me = new MailPerson(DemoData.Me, box.Address);
            var inbox = mail.Where(m => m.Mailbox == box.Id).ToList();
            var outbox = sent.Where(m => m.Mailbox == box.Id).ToList();
            store.SaveMailAccount(new MailAccount
            {
                Id = box.Id,
                DisplayName = box.Name,
                Address = box.Address,
                ImapHost = "imap." + box.Host,
                SmtpHost = "smtp." + box.Host,
                Created = created.AddSeconds(index),
                Signature = box.Signature,
            });
            foreach (var (path, name, role) in new[]
                     {
                         ("INBOX", "Inbox", FolderRole.Inbox), ("Drafts", "Drafts", FolderRole.Drafts), ("Sent", "Sent", FolderRole.Sent),
                         ("Archive", "Archive", FolderRole.Archive), ("Trash", "Trash", FolderRole.Trash),
                     })
            {
                store.SaveMailFolder(new MailFolder
                {
                    AccountId = box.Id, Path = path, Name = name, Role = role,
                    Unread = role == FolderRole.Inbox ? inbox.Count(m => !m.Seen) : 0,
                    Total = role == FolderRole.Inbox ? inbox.Count : role == FolderRole.Sent ? outbox.Count : 0,
                });
            }
            uint uid = 1;
            foreach (var item in inbox.OrderBy(m => m.Received))
            {
                var from = new MailPerson(item.FromName, item.FromAddress);
                var to = item.ToAddress is { } address ? new MailPerson(item.ToName, address) : box.Owner;
                var messageId = item.Id + "@demo.example";
                summaries.Add(new MailSummary
                {
                    AccountId = box.Id, Folder = "INBOX", Uid = uid, MessageId = messageId, Date = item.Received,
                    From = from, To = [to], Subject = item.Subject, Preview = Preview(item.Body), Seen = item.Seen,
                    Flagged = item.Flagged, Keywords = [item.Group], HasAttachments = item.AttachmentName is not null,
                });
                store.SaveMailBody(box.Id, "INBOX", uid, Message(from, to, item, messageId));
                uid++;
            }
            uint sentUid = 1;
            foreach (var item in outbox.OrderBy(m => m.Sent))
            {
                var to = new MailPerson(item.ToName, item.ToAddress);
                var messageId = item.Id + "@demo.example";
                summaries.Add(new MailSummary
                {
                    AccountId = box.Id, Folder = "Sent", Uid = sentUid, MessageId = messageId, Date = item.Sent,
                    From = me, To = [to], Subject = item.Subject, Preview = Preview(item.Body), Seen = true,
                });
                store.SaveMailBody(box.Id, "Sent", sentUid, Message(me, to, new DemoMail(item.Id, me.Name ?? "", me.Address, item.Subject, item.Body, item.Sent, ""), messageId));
                sentUid++;
            }
        }
        store.SaveMailSummaries(summaries);
    }

    // The things Claude and ChatGPT prepared: a charge for the long drive home from Cornwall, a chase for Sam's
    // receipts, and moving Alex's coffee so there is time to drive from York.
    private static List<Webignite.Core.Assistants.AssistantProposal> Proposals(DemoSet demo, DateTimeOffset now)
    {
        var list = new List<Webignite.Core.Assistants.AssistantProposal>
        {
            new()
            {
                Id = "demo-proposal-1", Kind = Webignite.Core.Assistants.ProposalKind.Task, From = "Claude", Created = now.AddMinutes(-20),
                Title = "Add the task: Book a charge for the drive home from Cornwall @Family", TaskLine = "Book a charge for the drive home from Cornwall @Family",
                Why = "The trip planner shows the seven-hour electric drive home has no charge planned",
            },
            new()
            {
                Id = "demo-proposal-2", Kind = Webignite.Core.Assistants.ProposalKind.Chase, From = "Claude", Created = now.AddMinutes(-15),
                Title = "Chase Sam Mercer: Receipts for this week", To = DemoData.SamEmail, Subject = "Receipts for this week",
                Body = "Hi Sam,\n\nCould you send me the receipts for the LNER tickets to Edinburgh and the Trainline ticket to Manchester? Photos are fine.\n\nThanks,\n" + DemoData.Me,
                Why = "Two card spends are past their 24 hours",
            },
        };
        if (demo.Events.FirstOrDefault(e => e.Title == "Coffee with Helen Ward") is { Start: { } start } coffee)
            list.Add(new()
            {
                Id = "demo-proposal-3", Kind = Webignite.Core.Assistants.ProposalKind.MoveMeeting, From = "ChatGPT", Created = now.AddMinutes(-5),
                Title = "Move Coffee with Helen Ward to 11:00", EventId = coffee.Id, NewDate = coffee.Date, NewStart = new TimeOnly(11, 0),
                NewEnd = new TimeOnly(11, 0).Add((coffee.End ?? start.AddMinutes(45)) - start),
                Why = "Alex can't get from BBC Radio York to Harrogate by 10:00, and asked for it to move",
            });
        return list;
    }

    // Each client's folder with a few short files, under a Clients folder in the demo's own data folder.
    private static void LoadFiles(AppServices services, IReadOnlyList<DemoFile> files)
    {
        if (files.Count == 0)
            return;
        var root = Path.Combine(Webignite.Data.DataPaths.Root(), "Clients");
        foreach (var file in files)
        {
            var folder = Path.Combine(root, file.Folder);
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, file.Name);
            File.WriteAllText(path, file.Text + "\n");
            File.SetLastWriteTime(path, DateTime.Now.AddDays(-file.DaysAgo));
        }
        services.Settings.Files = services.Settings.Files with { ClientRoot = root };
    }

    // A note's words as the editor keeps them: a paragraph a line, lines starting "- " as a list.
    private static string NoteHtml(string text)
    {
        var html = new StringBuilder();
        var inList = false;
        foreach (var line in text.Split('\n'))
        {
            var bullet = line.StartsWith("- ", StringComparison.Ordinal);
            if (bullet != inList)
            {
                html.Append(bullet ? "<ul>" : "</ul>");
                inList = bullet;
            }
            var words = System.Net.WebUtility.HtmlEncode(bullet ? line[2..] : line);
            html.Append(bullet ? $"<li>{words}</li>" : $"<p>{words}</p>");
        }
        if (inList)
            html.Append("</ul>");
        return html.ToString();
    }

    // A one-page PDF with a line of words on it, so the demo's receipts open in the PDF viewer.
    private static byte[] DemoPdf(string words)
    {
        var safe = new string([.. words.Where(c => c is >= ' ' and <= '~' && c is not '(' and not ')' and not '\\')]);
        var content = $"BT /F1 12 Tf 60 760 Td ({safe}) Tj ET";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        ];
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            pdf.Append(CultureInfo.InvariantCulture, $"{offset:0000000000} 00000 n \n");
        pdf.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static string Preview(string body)
    {
        var flat = string.Join(' ', body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return flat.Length <= 140 ? flat : flat[..140];
    }

    private static byte[] Message(MailPerson from, MailPerson to, DemoMail item, string messageId)
    {
        var message = new MimeKit.MimeMessage();
        message.From.Add(new MimeKit.MailboxAddress(from.Name, from.Address));
        message.To.Add(new MimeKit.MailboxAddress(to.Name, to.Address));
        message.Subject = item.Subject;
        message.Date = item.Received;
        message.MessageId = messageId;
        var text = new MimeKit.TextPart("plain") { Text = item.Body };
        if (item.AttachmentName is { } name)
        {
            var multipart = new MimeKit.Multipart("mixed") { text };
            multipart.Add(new MimeKit.MimePart("application", "pdf")
            {
                Content = new MimeKit.MimeContent(new MemoryStream(DemoPdf(item.AttachmentText ?? name))),
                ContentDisposition = new MimeKit.ContentDisposition(MimeKit.ContentDisposition.Attachment),
                ContentTransferEncoding = MimeKit.ContentEncoding.Base64,
                FileName = name,
            });
            message.Body = multipart;
        }
        else
            message.Body = text;
        using var stream = new MemoryStream();
        message.WriteTo(stream);
        return stream.ToArray();
    }
}
