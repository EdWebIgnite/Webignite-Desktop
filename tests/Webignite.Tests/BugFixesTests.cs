using System.Text.Json.Nodes;
using Webignite.Core.Books;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Files;
using Webignite.Core.Finance;
using Webignite.Core.Mail;
using Webignite.Core.Sync;
using Webignite.Core.Time;
using Webignite.Core.Tools;

namespace Webignite.Tests;

/// <summary>The rules behind the fixes from the bug review (docs/bug-review.md); each test names its finding.</summary>
public sealed class BugFixesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);

    // Business

    private static StoredDocument Paid(int minutesAgo) => Samples.InXero("1") with { Settled = new SettledState { As = Settlement.Paid, On = Now.AddMinutes(-minutesAgo) } };

    [Fact] // B3
    public void A_payment_reversed_in_Xero_makes_the_invoice_owed_again_but_not_one_just_recorded()
    {
        Assert.True(Receivables.PaymentReversed(Paid(60), XeroStatuses.Authorised, 450m, Now));
        Assert.False(Receivables.PaymentReversed(Paid(5), XeroStatuses.Authorised, 450m, Now));
        Assert.False(Receivables.PaymentReversed(Paid(60), XeroStatuses.Authorised, 0m, Now));
        Assert.False(Receivables.PaymentReversed(Paid(60), XeroStatuses.Paid, 450m, Now));
    }

    [Fact] // B3
    public void A_paid_invoice_is_read_for_sixty_days_and_then_left()
    {
        var paid = Paid(0);
        var on = DateOnly.FromDateTime(paid.Settled!.On.LocalDateTime);
        Assert.True(Receivables.NeedsChecking(paid, on.AddDays(60)));
        Assert.False(Receivables.NeedsChecking(paid, on.AddDays(61)));
    }

    [Fact] // B4
    public void A_deleted_invoices_number_isnt_given_to_the_next_one_but_can_be_typed()
    {
        var first = OwnInvoicing.Issue(Samples.Stored(), [], Now, "INV-1001")!;
        Assert.Equal("INV-1001", first.Own!.Number);
        var gone = DeletedNumbers.Add([], first);
        var counted = DeletedNumbers.Counted([], gone, DocumentKind.Invoice);

        Assert.Equal("INV-1002", OwnInvoicing.Issue(Samples.Stored(), counted, Now, "INV-1001")!.Own!.Number);
        var typed = Samples.Stored(Samples.Completed(Samples.NewInvoice()) with { Number = "INV-1001" });
        Assert.Equal("INV-1001", OwnInvoicing.Issue(typed, counted, Now)!.Own!.Number);
        Assert.Empty(DeletedNumbers.Counted([], gone, DocumentKind.Quote));
        Assert.Empty(DeletedNumbers.Without(gone, first));
    }

    [Fact] // B5
    public void A_renamed_client_is_still_found_by_the_old_name_unless_another_client_has_it_now()
    {
        var before = new Client { Id = "a", Name = "Karoo Coffee" };
        var after = ClientNames.Renamed(before, before with { Name = "Karoo Roasters" });
        Assert.Equal(["Karoo Coffee"], after.FormerNames);
        Assert.Equal(["Karoo Roasters", "Karoo Coffee"], ClientNames.All([after], "Karoo Roasters"));
        Assert.Equal(["Karoo Roasters", "Karoo Coffee"], ClientNames.All([after], "karoo coffee"));
        Assert.Equal(["Karoo Roasters"], ClientNames.All([after, new Client { Id = "b", Name = "Karoo Coffee" }], "Karoo Roasters"));
        // Named back: the name now isn't also a former one.
        Assert.Equal(["Karoo Roasters"], ClientNames.Renamed(after, after with { Name = "Karoo Coffee" }).FormerNames);
    }

    [Fact] // B9
    public void VAT_on_an_invoice_is_owed_to_SARS_and_not_income()
    {
        var invoice = OwnInvoicing.Issue(Samples.Stored(), [], Now)!;
        invoice = invoice with { Document = invoice.Document with { VatRate = 15, TaxTotal = 67.50m, Total = 517.50m } };
        var chart = ChartOfAccounts.Default;
        var lines = Postings.For(invoice, chart).SelectMany(j => j.Lines).ToList();
        Assert.Equal(67.50m, lines.Where(l => l.Account == "2350").Sum(l => l.Credit));
        Assert.Equal(450m, lines.Where(l => l.Account.StartsWith('4')).Sum(l => l.Credit));
    }

    [Fact] // B27
    public void Personal_spending_on_a_business_card_isnt_an_expense()
    {
        MoneyEntry Spent(decimal amount, string category) => new() { Id = category, Kind = EntryKind.Expense, Date = Samples.Today, Amount = amount, Category = category };
        MoneyEntry[] entries = [Spent(100m, "Software"), Spent(40m, Cards.Personal)];
        Assert.Equal(100m, Ledger.Sum(entries, EntryKind.Expense));
        Assert.Contains("paid back", Ledger.PersonalLine(entries), StringComparison.Ordinal);
        Assert.Equal("", Ledger.PersonalLine([entries[0]]));
        Assert.Equal("2200", ChartOfAccounts.ForExpenseCategory(Cards.Personal));
    }

    // Mail

    private static MailSummary Mail(uint uid, string subject, string from, string to, int days) => new()
    {
        AccountId = "work", Folder = "INBOX", Uid = uid, Subject = subject, Date = Now.AddDays(days), MessageId = $"<{uid}@x>",
        From = new MailPerson(null, from), To = [new MailPerson(null, to)],
    };

    [Fact] // M2
    public void Mail_with_the_same_subject_from_different_people_stays_apart()
    {
        const string me = "eddie@webignite.example";
        int Threads(params MailSummary[] mail) => MailThreads.Group(mail, own: [me]).Count;
        Assert.Equal(2, Threads(Mail(1, "Invoice", "a@one.example", me, 0), Mail(2, "Re: Invoice", "b@two.example", me, 1)));
        Assert.Equal(1, Threads(Mail(1, "Invoice", me, "a@one.example", 0), Mail(2, "Re: Invoice", "a@one.example", me, 1)));
        Assert.Equal(2, Threads(Mail(1, "Invoice", me, "a@one.example", 0), Mail(2, "Re: Invoice", "a@one.example", me, 120)));
    }

    [Fact] // M19
    public void A_clients_mail_about_an_invoice_stays_in_the_inbox()
    {
        var mail = Mail(1, "Invoice INV-99", "accounts@bosveld.example", "me@x.example", 0) with { HasAttachments = true };
        var settings = new MoneySortSettings();
        Assert.Equal(MoneyKind.Invoice, MoneyMail.Spot(mail, settings, [], []));
        Assert.Null(MoneyMail.Spot(mail, settings, [], [], a => a.EndsWith("bosveld.example", StringComparison.Ordinal)));
    }

    [Theory] // M1
    [InlineData("127.0.0.1", 1143, false)]
    [InlineData("mail.bosveld.example", 143, true)]
    [InlineData("mail.bosveld.example", 587, true)]
    [InlineData("mail.bosveld.example", 25, true)]
    public void Another_computers_mail_server_is_never_spoken_to_without_encryption(string host, int port, bool must)
    {
        var security = Webignite.Mail.MailTls.Security(host, port);
        Assert.Equal(must, security is MailKit.Security.SecureSocketOptions.StartTls or MailKit.Security.SecureSocketOptions.SslOnConnect);
    }

    [Fact] // M18
    public void A_PDF_Apple_Mail_puts_in_the_writing_is_a_file_and_a_picture_the_writing_shows_isnt()
    {
        var pdf = new MimeKit.MimePart("application", "pdf") { ContentDisposition = new MimeKit.ContentDisposition("inline"), FileName = "Quote.pdf", Content = new MimeKit.MimeContent(new MemoryStream([1, 2, 3])) };
        var logo = new MimeKit.MimePart("image", "png") { ContentDisposition = new MimeKit.ContentDisposition("inline"), ContentId = "logo@x", FileName = "logo.png", Content = new MimeKit.MimeContent(new MemoryStream([4])) };
        var message = new MimeKit.MimeMessage { Subject = "Quote", Body = new MimeKit.Multipart("mixed") { new MimeKit.TextPart("html") { Text = "<p>Hi <img src=\"cid:logo@x\"></p>" }, pdf, logo } };
        using var raw = new MemoryStream();
        message.WriteTo(raw, TestContext.Current.CancellationToken);
        Assert.Equal(["Quote.pdf"], Webignite.Mail.MailReader.Read(raw.ToArray(), false).Attachments.Select(a => a.FileName));
    }

    // Planner

    private static JsonNode Google(string start, string end) =>
        JsonNode.Parse("{\"id\":\"g1\",\"summary\":\"Leave\",\"start\":" + start + ",\"end\":" + end + "}")!;

    private static IReadOnlyList<CalendarEvent> Days(JsonNode item) =>
        GoogleEvents.ReadDays(item, "sam", "cal", TimeZoneInfo.Utc, new(2026, 11, 1), new(2026, 11, 30));

    [Fact] // P3
    public void An_entry_over_several_days_is_on_each_of_them()
    {
        var leave = Days(Google("""{"date":"2026-11-09"}""", """{"date":"2026-11-14"}"""));
        Assert.Equal([9, 10, 11, 12, 13], leave.Select(e => e.Date.Day));
        Assert.Equal(5, leave.Select(e => e.Id).Distinct().Count());
        Assert.All(leave, e => Assert.Null(e.Start));
        Assert.Single(leave, e => !e.Span!.Continues);

        Assert.Null(Assert.Single(Days(Google("""{"date":"2026-11-09"}""", """{"date":"2026-11-10"}"""))).Span);
        // Begun before the days read, the rest of it still shows.
        Assert.Equal([1, 2], Days(Google("""{"date":"2026-10-30"}""", """{"date":"2026-11-03"}""")).Select(e => e.Date.Day));

        var trip = Days(Google("""{"dateTime":"2026-11-09T18:00:00Z"}""", """{"dateTime":"2026-11-11T08:00:00Z"}"""));
        Assert.Equal([(new TimeOnly(18, 0), new TimeOnly(23, 59)), (null, null), (TimeOnly.MinValue, new TimeOnly(8, 0))], trip.Select(e => (e.Start, e.End)));
    }

    [Fact] // P3
    public void Moving_one_day_of_it_moves_all_of_it_and_keeps_its_length()
    {
        var leave = Days(Google("""{"date":"2026-11-09"}""", """{"date":"2026-11-14"}"""));
        var body = GoogleEvents.Patch(leave[2] with { Date = leave[2].Date.AddDays(7) }, "UTC");
        Assert.Equal(("2026-11-16", "2026-11-21"), ((string?)body["start"]!["date"], (string?)body["end"]!["date"]));
        // Put back by Undo.
        var back = GoogleEvents.Patch(leave[2], "UTC");
        Assert.Equal(("2026-11-09", "2026-11-14"), ((string?)back["start"]!["date"], (string?)back["end"]!["date"]));
    }

    [Fact] // P3
    public void A_later_day_of_an_entry_isnt_announced_as_starting()
    {
        var trip = Days(Google("""{"dateTime":"2026-11-09T18:00:00Z"}""", """{"dateTime":"2026-11-11T08:00:00Z"}"""));
        Assert.Empty(Reminders.Upcoming([], new Dictionary<string, string>(), trip, new DateTime(2026, 11, 11, 0, 0, 0), 10, TimeSpan.FromHours(1)));
        Assert.Single(Reminders.Upcoming([], new Dictionary<string, string>(), trip, new DateTime(2026, 11, 9, 17, 55, 0), 10, TimeSpan.FromHours(1)));
    }

    private static MeetingInvite Invite(string more, string method = "REQUEST") => MeetingInvites.FromCalendar(
        $"BEGIN:VCALENDAR\r\nMETHOD:{method}\r\nBEGIN:VEVENT\r\nUID:abc@x\r\nSUMMARY:Stand-up\r\nDTSTART:20261102T090000Z\r\nDTEND:20261102T091500Z\r\n{more}END:VEVENT\r\nEND:VCALENDAR\r\n", TimeZoneInfo.Utc)!;

    [Fact] // P5
    public void A_cancelled_meeting_is_seen_as_cancelled()
    {
        Assert.False(Invite("").Cancelled);
        Assert.True(Invite("", "CANCEL").Cancelled);
        Assert.True(Invite("STATUS:CANCELLED\r\n").Cancelled);
        Assert.Equal("abc@x", Invite("").InviteId);
        Assert.Equal(new DateOnly(2026, 11, 9), Invite("RECURRENCE-ID:20261109T090000Z\r\n", "CANCEL").OneDate);
    }

    [Theory] // P5
    [InlineData("FREQ=DAILY;COUNT=3", "02 03 04")]
    [InlineData("FREQ=WEEKLY;COUNT=3", "02 09 16")]
    [InlineData("FREQ=WEEKLY;BYDAY=MO,WE;UNTIL=20261111T235959Z", "02 04 09 11")]
    [InlineData("FREQ=WEEKLY;INTERVAL=2;COUNT=2", "02 16")]
    [InlineData("FREQ=MONTHLY;BYDAY=1MO;UNTIL=20261130T000000Z", "02")]
    public void A_repeating_invite_gives_each_of_its_dates(string rule, string days) =>
        Assert.Equal(days, string.Join(" ", InviteRepeats.Days(rule, new(2026, 11, 2), [], new(2026, 11, 2))!.Select(d => d.ToString("dd", System.Globalization.CultureInfo.InvariantCulture))));

    [Fact] // P5
    public void A_repeating_invite_leaves_out_the_dates_it_says_and_stops_after_six_months()
    {
        var invite = Invite("RRULE:FREQ=WEEKLY\r\nEXDATE:20261109T090000Z\r\n");
        var days = InviteRepeats.Days(invite.Repeats!, invite.Date!.Value, invite.LeftOut, invite.Date.Value)!;
        Assert.DoesNotContain(new DateOnly(2026, 11, 9), days);
        Assert.InRange(days[^1], new(2027, 4, 26), new(2027, 5, 2));
        Assert.Equal([new(2027, 1, 31), new(2027, 3, 31)], InviteRepeats.Days("FREQ=MONTHLY;COUNT=2", new(2027, 1, 31), [], new(2027, 1, 31))!);
        Assert.Equal([new(2026, 11, 27), new(2026, 12, 25)], InviteRepeats.Days("FREQ=MONTHLY;BYDAY=-1FR;COUNT=2", new(2026, 11, 27), [], new(2026, 11, 27))!);
        // A yearly one is read two years ahead (P40).
        Assert.Equal([new(2026, 11, 2), new(2027, 11, 2), new(2028, 11, 2)], InviteRepeats.Days("FREQ=YEARLY", new(2026, 11, 2), [], new(2026, 11, 2))!);
    }

    [Fact] // X4
    public void Moving_a_meeting_says_when_guests_are_mailed()
    {
        var meeting = new CalendarEvent { Id = "1", Title = "Board", Date = Samples.Today, GoogleId = "g", Attendees = ["a@x.example", "b@x.example"] };
        Assert.Contains("2 guests", DiaryProposals.GuestsTold(meeting), StringComparison.Ordinal);
        Assert.Null(DiaryProposals.GuestsTold(meeting with { GoogleId = null }));
        Assert.Null(DiaryProposals.GuestsTold(meeting with { Attendees = [] }));
    }

    [Fact] // P4
    public void A_timer_left_running_overnight_is_pointed_out()
    {
        Assert.Null(TimeRules.LeftRunning(TimeSpan.FromHours(9), 540));
        Assert.Contains("is kept", TimeRules.LeftRunning(TimeSpan.FromHours(30), 1440), StringComparison.Ordinal);
    }

    // Computer

    [Fact] // C3
    public void Words_put_on_a_page_go_with_it_when_pages_move()
    {
        PdfStamp[] stamps = [new(0, 0, 0, 1, 1) { Text = "first" }, new(2, 0, 0, 1, 1) { Text = "third" }];
        Assert.Equal([(0, "third"), (1, "first")], PdfPlan.Follow(stamps, [2, 0]).Select(s => (s.Page, s.Text!)));
    }

    [Fact] // C5
    public void A_move_only_removes_what_was_copied_as_it_was()
    {
        var folder = Directory.CreateTempSubdirectory("webignite-move-").FullName;
        try
        {
            string Make(string name, string text) { var path = Path.Combine(folder, name); File.WriteAllText(path, text); return path; }
            CopiedFile Was(string path) => new(path, new FileInfo(path).Length, File.GetLastWriteTimeUtc(path));
            var (still, changed) = (Make("still.txt", "a"), Make("changed.txt", "a"));
            var copied = new[] { still, changed }.ToDictionary(p => p, Was);
            var late = Make("late.txt", "saved while copying");
            File.WriteAllText(changed, "changed since");

            Assert.False(FileMoves.RemoveMoved(folder, copied));
            Assert.Equal([changed, late], Directory.GetFiles(folder).Order());
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact] // C4
    public void A_photo_turned_in_place_keeps_what_the_camera_wrote_but_says_it_is_upright()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".jpg");
        try
        {
            using (var bitmap = new SkiaSharp.SKBitmap(40, 20))
            {
                bitmap.Erase(SkiaSharp.SKColors.Teal);
                using var plain = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90);
                File.WriteAllBytes(file, WithExif(plain.ToArray(), orientation: 6));
            }
            Webignite.Tools.PictureTools.Rotate(file, 90);
            var saved = File.ReadAllBytes(file);
            var at = saved.AsSpan().IndexOf("Exif\0\0"u8);
            Assert.True(at > 0);
            var entries = saved.AsSpan(at + 6 + 10);
            Assert.Equal((0x0112, 1), (entries[0] << 8 | entries[1], entries[8] << 8 | entries[9]));
            Assert.Equal((0x013B, (byte)'E'), (entries[12] << 8 | entries[13], entries[20]));
            using var picture = SkiaSharp.SKCodec.Create(file);
            Assert.Equal(SkiaSharp.SKEncodedOrigin.TopLeft, picture.EncodedOrigin);
        }
        finally
        {
            File.Delete(file);
        }
    }

    // The smallest camera details: which way up, and an artist of "Ed".
    private static byte[] WithExif(byte[] jpeg, byte orientation)
    {
        byte[] tiff = [0x4D, 0x4D, 0, 42, 0, 0, 0, 8, 0, 2, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, 0x01, 0x3B, 0, 2, 0, 0, 0, 3, (byte)'E', (byte)'d', 0, 0, 0, 0, 0, 0];
        byte[] body = [.. "Exif\0\0"u8, .. tiff];
        return [0xFF, 0xD8, 0xFF, 0xE1, (byte)((body.Length + 2) >> 8), (byte)(body.Length + 2), .. body, .. jpeg.AsSpan(2)];
    }

    [Fact] // X1
    public void Data_that_cant_be_unlocked_is_put_aside_whole()
    {
        var folder = Directory.CreateTempSubdirectory("webignite-locked-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "webignite.db"), "locked");
            File.WriteAllText(Path.Combine(folder, "vault.key"), "key");
            var aside = Webignite.Data.LockedData.PutAside(folder, Now);
            Assert.False(File.Exists(Path.Combine(folder, "webignite.db")));
            Assert.Equal("locked", File.ReadAllText(Path.Combine(aside, "webignite.db")));
            Assert.Equal("key", File.ReadAllText(Path.Combine(aside, "vault.key")));

            // The passwords stay, unless they can't be opened either, as on a Mac whose Keychain lost Ignis's key.
            var passwords = Path.Combine(folder, "secrets.bin");
            File.WriteAllText(passwords, "passwords");
            Webignite.Data.LockedData.PutAside(folder, Now.AddSeconds(1));
            Assert.True(File.Exists(passwords));
            aside = Webignite.Data.LockedData.PutAside(folder, Now.AddSeconds(2), withPasswords: true);
            Assert.False(File.Exists(passwords));
            Assert.Equal("passwords", File.ReadAllText(Path.Combine(aside, "secrets.bin")));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // Sync

    [Fact] // X14
    public void Changes_to_different_parts_of_a_record_are_both_kept()
    {
        static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();
        var agreed = Json("""{"name":"Karoo","phone":"1","notes":"n","inner":{"a":1,"b":1}}""");
        var older = Json("""{"name":"Karoo","phone":"2","notes":"older","inner":{"a":2,"b":1}}""");
        var newer = Json("""{"name":"Karoo Coffee","phone":"1","notes":"newer","inner":{"a":1,"b":2},"extra":true}""");
        var merged = ThreeWay.Merge(agreed, older, newer, new HashSet<string> { "inner" });
        Assert.True(JsonNode.DeepEquals(Json("""{"name":"Karoo Coffee","phone":"2","notes":"newer","inner":{"a":2,"b":2},"extra":true}"""), merged), merged.ToJsonString());
        // Taken out by one and left alone by the other: it stays out.
        Assert.False(ThreeWay.Merge(agreed, Json("""{"name":"Karoo","notes":"n"}"""), agreed).ContainsKey("phone"));
    }
}
