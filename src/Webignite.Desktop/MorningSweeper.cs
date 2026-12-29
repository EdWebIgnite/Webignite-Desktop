using Webignite.Core.Alerts;
using Webignite.Core.Calendar;
using Webignite.Core.Finance;
using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Desktop;

/// <summary>
/// The morning sweep (<see cref="MorningSweepSchedule"/>): once a day at the time chosen it sorts every inbox into the
/// triage groups, finds sent mail gone quiet, checks the diaries, matches receipts in mail to card spends, keeping
/// the sure ones, and lists the next working day's meetings with a brief ready for each (Meeting briefs). What it did is kept (setting <c>morning-sweep</c>) for My day's Your morning card, Overview and the
/// connector, and a note says it is ready (not outside the working day). Runs from <see cref="BackgroundJobs"/>'
/// minute with no page open; the reading runs off the screen's thread. Nothing is sent: a chase only opens in Mail.
/// </summary>
public sealed class MorningSweeper(AppServices services)
{
    private Task? running;

    /// <summary>Today's result changed: the card and Overview show it again.</summary>
    public event Action? Changed;

    public bool IsRunning => running is { IsCompleted: false };

    /// <summary>The minute's look: runs it when due, else tells a result still waiting to be told once the quiet ends.</summary>
    public void Tick(DateTimeOffset now)
    {
        if (IsRunning)
            return;
        if (tries.MayRun(now) && MorningSweepSchedule.Due(services.Settings.MorningSweep, services.Settings.MorningLastRun, now, services.Settings.Sweep, services.Settings.Diaries))
        {
            running = RunAsync(now, byHand: false);
            running.Forget("Running the morning sweep");
            return;
        }
        TellIfReady(now);
    }

    /// <summary>"Run the morning sweep now": runs it again today, whatever ran before.</summary>
    public Task RunNowAsync()
    {
        if (IsRunning)
            return running!;
        running = RunAsync(DateTimeOffset.Now, byHand: true);
        return running;
    }

    private readonly RunTries tries = new();

    // One that fails by itself is tried again later: the day isn't marked as done after all.
    private async Task RunAsync(DateTimeOffset now, bool byHand)
    {
        var before = services.Settings.MorningLastRun;
        try
        {
            await RunOnceAsync(now, byHand);
            tries.Worked();
        }
        catch
        {
            if (!byHand && tries.Failed(now))
                services.Settings.MorningLastRun = before;
            throw;
        }
    }

    private async Task RunOnceAsync(DateTimeOffset now, bool byHand)
    {
        var settings = services.Settings.MorningSweep;
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        // Marked first, so a run that fails isn't tried again every minute.
        services.Settings.MorningLastRun = today;
        var result = new MorningResult { Day = today, At = now, Told = byHand };
        if (settings.SortInbox)
        {
            var toSort = InboxSorting.ToSort(services);
            var (sorted, problems) = await InboxSorting.SortAsync(services, toSort);
            result = result with
            {
                Sorted = true,
                SortedMail = sorted,
                Groups = [.. sorted.GroupBy(s => s.Keyword).Select(g => new GroupCount(g.Key, g.Count()))],
                Problems = problems,
            };
        }
        if (settings.Receipts)
            await ReceiptFinding.FetchAsync(services, now.AddDays(-ReceiptMatching.LookBackDays));
        // Who has answered, or was mailed, in mail that isn't on this PC, so nobody is nagged about for nothing.
        if (settings.GoneQuiet || settings.KeepInTouch)
            await services.MailBeyond.LookAsync(now);
        var looked = await Task.Run(() => Look(settings, now, readPdf: true));
        result = Keep(result, looked).After(services.Settings.Morning);
        services.Settings.Morning = result;
        Changed?.Invoke();
        TellIfReady(now);
    }

    /// <summary>
    /// The demo's morning, as if it ran at 08:00: the demo's mail as the sort put it in its groups, and the real
    /// checks over the demo's sent mail, diaries and receipt mail. PDFs aren't read, so nothing heavy is loaded.
    /// </summary>
    public void SeedDemo(DateTimeOffset at)
    {
        var today = DateOnly.FromDateTime(at.LocalDateTime);
        var sorted = Summaries.Inbox(services, 300)
            .SelectMany(m => m.Keywords.Where(k => Triage.OfKeyword(k) is not null).Take(1).Select(k => new SortedMail(m.AccountId, m.Folder, m.Uid, k)))
            .ToList();
        var result = new MorningResult
        {
            Day = today, At = at, Told = true, Sorted = true, SortedMail = sorted,
            Groups = [.. sorted.GroupBy(s => s.Keyword).Select(g => new GroupCount(g.Key, g.Count()))],
        };
        services.Settings.Morning = Keep(result, Look(services.Settings.MorningSweep, at, readPdf: false));
        services.Settings.MorningLastRun = today;
    }

    /// <summary>What the read-only steps found: mail gone quiet, diary problems, receipt matches with the sure ones' files.</summary>
    private sealed record Looked(IReadOnlyList<UnansweredMail>? Quiet, IReadOnlyList<DiaryFlag>? Diary,
        IReadOnlyList<(ReceiptMatch Match, ReceiptFound Found, byte[]? File)>? Receipts, IReadOnlyList<Webignite.Core.Clients.TouchDue>? Touch,
        IReadOnlyList<BriefMeeting>? Briefs = null);

    // Reads the store only (and PDFs' words), so it runs off the screen's thread.
    private Looked Look(MorningSweepSettings settings, DateTimeOffset now, bool readPdf)
    {
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var quiet = settings.GoneQuiet ? MailWaiting.Find(services, now, settings.QuietAfterDays) : null;
        IReadOnlyList<DiaryFlag>? diary = null;
        if (settings.DiaryCheck)
        {
            var events = services.Store.ListEvents(today, today.AddDays(14));
            diary = Problems(events, services.Settings.Diaries, today, AttendeeZones.Of(services));
        }
        var receipts = settings.Receipts ? Receipts(now, readPdf) : null;
        var touch = settings.KeepInTouch ? KeepInTouch.Find(services, today) : null;
        IReadOnlyList<BriefMeeting>? briefs = null;
        if (settings.MeetingBriefs)
        {
            var next = MeetingBriefs.NextWorkingDay(today);
            briefs = [.. MeetingBriefs.Worth(services.Store.ListEvents(next, next), services.Settings.Diaries, next).Select(e => new BriefMeeting(e.Id, e.Title, e.Date, e.Start))];
        }
        return new Looked(quiet, diary, receipts, touch, briefs);
    }

    /// <summary>The diary problems the morning cares about: serious ones today and tomorrow, and clashes in the two weeks ahead.</summary>
    internal static IReadOnlyList<DiaryFlag> Problems(IReadOnlyList<CalendarEvent> events, DiarySettings diaries, DateOnly today,
        IReadOnlyDictionary<string, string>? zones = null) =>
        [.. Diaries.Check(events, diaries, today, today.AddDays(14), zones)
            .Where(f => (f.Date <= today.AddDays(1) && f.Serious) || f.Kind == DiaryFlagKind.Clash)];

    // Puts what was found into the result, keeping the sure receipts now (on the screen's thread).
    private MorningResult Keep(MorningResult result, Looked looked)
    {
        if (looked.Quiet is { } quiet)
            result = result with
            {
                QuietChecked = true,
                Quiet = [.. quiet.Take(20).Select(q => new QuietMail(q.Mail.AccountId, q.Mail.Folder, q.Mail.Uid, q.Mail.MessageId, q.To,
                    q.Mail.To.FirstOrDefault()?.Address, q.Mail.Subject, q.Mail.Date, q.Days, q.Nudged))],
            };
        if (looked.Diary is { } diary)
            result = result with { DiaryChecked = true, Diary = [.. diary.Select(f => new DiaryProblem(f.Kind, f.Date, f.Text, [.. f.Events.Select(e => e.Id)]))] };
        if (looked.Touch is { } touch)
            result = result with
            {
                TouchChecked = true,
                Touch = [.. touch.Take(10).Select(t => new TouchPerson(t.Person.Id, t.Person.Name, t.Person.Email, t.Last))],
            };
        if (looked.Briefs is { } briefs)
            result = result with { BriefsChecked = true, Briefs = briefs };
        if (looked.Receipts is { } receipts)
        {
            var (kept, check) = ReceiptFinding.Keep(services, receipts);
            result = result with { ReceiptsChecked = true, Kept = kept, ToCheck = check };
        }
        return result;
    }

    private List<(ReceiptMatch, ReceiptFound, byte[]?)> Receipts(DateTimeOffset now, bool readPdf)
    {
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var waiting = Cards.ReceiptsDue(services.Settings.Cards, services.Store.ListEntries(today.AddDays(-14), today), now).Select(d => d.Entry).ToList();
        return ReceiptFinding.Find(services, waiting, now.AddDays(-ReceiptMatching.LookBackDays), readPdf);
    }

    /// <summary>Tells "Your morning sweep is ready" once, when it ran by itself, outside quiet hours.</summary>
    private void TellIfReady(DateTimeOffset now)
    {
        var result = services.Settings.Morning;
        if (result.Told || result.Dismissed || result.Day != DateOnly.FromDateTime(now.LocalDateTime)
            || Sweeps.IsQuiet(services.Settings.Sweep, services.Settings.Diaries, now))
            return;
        services.Settings.Morning = result with { Told = true };
        services.Notify("Your morning sweep is ready", MorningLines.Note(result), () => services.Go.MyTasks());
    }

    // What the card's buttons do, each on the result as stored now.

    private void Change(Func<MorningResult, MorningResult> change)
    {
        services.Settings.Morning = change(services.Settings.Morning);
        Changed?.Invoke();
    }

    /// <summary>Dismissed for today: the card goes until tomorrow's run.</summary>
    public void Dismiss() => Change(r => r with { Dismissed = true });

    /// <summary>Takes off only the groups this morning's sort put on. Returns a problem to show, with the sort still there to undo, or null.</summary>
    public async Task<string?> UndoSortAsync()
    {
        var result = services.Settings.Morning;
        if (result.SortUndone || result.SortedMail.Count == 0)
            return null;
        var (_, problems) = await InboxSorting.UnsortAsync(services, result.SortedMail);
        if (problems.Count > 0)
            return "Some mail is still in its group: " + string.Join(" ", problems) + " Click Undo again to try once more.";
        Change(r => r with { SortUndone = true });
        return null;
    }

    /// <summary>Takes off the receipts this morning kept by itself.</summary>
    public void UndoReceipts()
    {
        var result = services.Settings.Morning;
        if (result.KeptUndone)
            return;
        foreach (var kept in result.Kept)
            ReceiptKeeping.TakeOff(services, kept.EntryId, kept.EntryDate, kept.FileName);
        Change(r => r with { KeptUndone = true });
    }

    /// <summary>Use this: the mail's file becomes the spend's receipt (with its own note and Undo), and the row goes.</summary>
    public bool UseThis(ReceiptFound found)
    {
        if (!ReceiptFinding.UseThis(services, found))
            return false;
        Change(r => r with { ToCheck = [.. r.ToCheck.Where(c => c.MailKey != found.MailKey || c.EntryId != found.EntryId)] });
        return true;
    }

    /// <summary>Not this: the match is turned down for good (Undo brings it back), and the row goes.</summary>
    public void NotThis(ReceiptFound found)
    {
        var pair = found.MailKey + "|" + found.EntryId;
        services.Settings.ReceiptMatches = services.Settings.ReceiptMatches.Turn(pair);
        Change(r => r with { ToCheck = [.. r.ToCheck.Where(c => c != found)] });
        services.OfferUndo($"Not the receipt for {found.Party ?? "that spend"}", () =>
        {
            services.Settings.ReceiptMatches = services.Settings.ReceiptMatches.Take(pair);
            Change(r => r.ToCheck.Contains(found) ? r : r with { ToCheck = [.. r.ToCheck, found] });
        });
    }

    /// <summary>Opens a short chase for a mail gone quiet in Mail. Returns a problem to show, or null; nothing is sent.</summary>
    public string? DraftChase(QuietMail quiet) => MailWaiting.DraftChase(services, new UnansweredMail(Summary(quiet), quiet.Days, quiet.Nudged));

    /// <summary>Stop waiting for a mail gone quiet: it leaves the list now and from now on (Undo brings it back).</summary>
    public void StopWaiting(QuietMail quiet)
    {
        if (quiet.MessageId is not { Length: > 0 } id)
        {
            Change(r => r with { Quiet = [.. r.Quiet.Where(q => q != quiet)] });
            return;
        }
        MailWaiting.StopWaiting(services, Summary(quiet), () => Change(r => services.Settings.Waiting.Stopped.Contains(id.Trim())
            ? r with { Quiet = [.. r.Quiet.Where(q => q != quiet)] }
            : r.Quiet.Contains(quiet) ? r : r with { Quiet = [.. r.Quiet, quiet] }));
    }

    /// <summary>Write a mail to someone due to be in touch with: a short note opened in Mail. Returns a problem to show, or null.</summary>
    public string? WriteTo(TouchPerson touch) =>
        services.Contacts.Get(touch.PersonId) is { } person ? KeepInTouch.WriteTo(services, person) : "They are no longer in Contacts.";

    /// <summary>Snooze 2 weeks: they leave the list (Undo brings them back).</summary>
    public void SnoozeTouch(TouchPerson touch)
    {
        KeepInTouch.Snooze(services, touch.PersonId, DateOnly.FromDateTime(DateTime.Today));
        Change(r => r with { Touch = [.. r.Touch.Where(t => t.PersonId != touch.PersonId)] });
    }

    private MailSummary Summary(QuietMail quiet) =>
        services.Store.GetMailSummary(quiet.AccountId, quiet.Folder, quiet.Uid)
        ?? new MailSummary
        {
            AccountId = quiet.AccountId, Folder = quiet.Folder, Uid = quiet.Uid, MessageId = quiet.MessageId, Subject = quiet.Subject, Date = quiet.Sent,
            To = quiet.ToAddress is { } address ? [new MailPerson(quiet.To, address)] : [],
        };

    /// <summary>The changes that would fix today's diary problems, matched to each problem by its meetings.</summary>
    public IReadOnlyList<(DiaryProblem Problem, DiaryProposal? Fix)> DiaryFixes()
    {
        var result = services.Settings.Morning;
        var events = services.Store.ListEvents(result.Day, result.Day.AddDays(14));
        var flags = Problems(events, services.Settings.Diaries, result.Day);
        var proposals = DiaryProposals.For(flags, events, services.Settings.Diaries);
        return [.. result.Diary.Select(p => (p, proposals.FirstOrDefault(f => p.EventIds.Contains(f.Before.Id) && p.EventIds.Count == 2
            && (f.Kind == p.Kind))))];
    }

    /// <summary>Makes a fix (Google too, for a meeting from there), with Undo; the problem leaves the card.</summary>
    public async Task<string?> FixAsync(DiaryProblem problem, DiaryProposal fix)
    {
        if (await services.GoogleDiaries.MakeAsync(fix) is { } trouble)
            return trouble;
        Change(r => r with { Diary = [.. r.Diary.Where(d => d.Kind != problem.Kind || d.Date != problem.Date || d.Text != problem.Text)] });
        return null;
    }
}
