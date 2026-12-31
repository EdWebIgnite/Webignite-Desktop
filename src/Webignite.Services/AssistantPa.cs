using System.Globalization;
using Webignite.Core;
using Webignite.Core.Alerts;
using Webignite.Core.Assistants;
using Webignite.Core.Calendar;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Mail;
using Webignite.Core.Overview;
using Webignite.Core.People;
using Webignite.Core.Projects;
using Webignite.Data;

namespace Webignite.Services;

/// <summary>
/// The assistant's view of the PA work for Claude and ChatGPT: read the day, the matrix, who is waited on, the two
/// weeks ahead, diary problems, the inbox by group, card spends and receipts and the sweep;
/// and prepare what the person then confirms or declines in Webignite (a task, a meeting moved, a reply, a summary,
/// a chase). Nothing here sends, books, pays, approves or deletes; a prepared action only waits.
/// </summary>
public sealed class AssistantPa(LocalStore store, TimeProvider? clock = null)
{
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
    private DateTimeOffset Now => clock.GetLocalNow();

    /// <summary>Which assistant is asking: Claude or ChatGPT.</summary>
    public string Who { get; set; } = "Claude";

    private T Setting<T>(string name) where T : new() => store.GetSetting<T>(name) ?? new T();
    private List<T> List<T>(string name) => store.GetSetting<List<T>>(name) ?? [];
    private DiarySettings Diaries => Setting<DiarySettings>("diaries");
    // What My tasks shows the person: tasks given to them or to nobody in running projects, and their own to-dos.
    private IReadOnlyList<ProjectTask> Tasks
    {
        get
        {
            var me = Setting<TeamSettings>("team").Me?.Id ?? "";
            return [.. new ProjectService(store, () => Actors.Claude, clock).Mine(me),
                .. store.ListTasks().Where(t => !t.Done).Select(t => MyWork.ToTask(t, "", me, null, t.Id))];
        }
    }
    private string? PersonName(string? id) => id is null ? null : Setting<TeamSettings>("team").People.FirstOrDefault(p => p.Id == id)?.Name;
    private string? CompanyName(string? id) => WhoFor.Of(Setting<CompanySettings>("companies"), id)?.Name;
    private static string D(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string? T(TimeOnly? time) => time?.ToString("HH:mm", CultureInfo.InvariantCulture);

    public sealed record Meeting(string Id, string Date, string? Start, string? End, string Title, string? Diary, string? Where, string? JoinLink, IReadOnlyList<string> Problems);
    public sealed record TaskLine(string Id, string Title, string? Due, string? For, string? Company, string Priority, bool Urgent, string? WaitingFor);
    public sealed record Day(string Date, IReadOnlyList<Meeting> Meetings, IReadOnlyList<TaskLine> Due, IReadOnlyList<TaskLine> Overdue, IReadOnlyList<string> WaitingOn, IReadOnlyList<string> Sweep);

    private TaskLine Line(ProjectTask t) =>
        new(t.Id, t.Title, t.Due is { } d ? D(d) : null, PersonName(t.For), CompanyName(t.CompanyId), t.Priority.ToString(), t.Urgent, t.WaitingFor);

    private List<Meeting> Meetings(DateOnly from, DateOnly to)
    {
        var events = store.ListEvents(from, to);
        var flags = Core.Calendar.Diaries.Check(events, Diaries, from, to);
        return [.. events.OrderBy(e => e.Date).ThenBy(e => e.Start ?? TimeOnly.MinValue).Select(e => new Meeting(e.Id, D(e.Date), T(e.Start), T(e.End), e.Title, e.Calendar, e.Location, e.JoinLink,
            [.. flags.Where(f => f.Events.Any(x => x.Id == e.Id)).Select(f => f.Text)]))];
    }

    /// <summary>Today: meetings with their problems, tasks due and overdue, who is waited on, and what the sweep found.</summary>
    public Day MyDay()
    {
        var today = Today;
        var tasks = Tasks.Where(t => !t.Done).ToList();
        return new Day(D(today), Meetings(today, today),
            [.. tasks.Where(t => t.Due == today).Select(Line)], [.. tasks.Where(t => t.Due < today).OrderBy(t => t.Due).Select(Line)],
            [.. tasks.Where(Waiting.IsWaiting).Select(t => $"{t.WaitingFor}: {t.Title} ({Waiting.Line(t, today)})")],
            [.. Setting<SweepResult>("sweep").Alerts.Select(a => $"{a.Title}: {a.Text}")]);
    }

    public sealed record Box(string Name, string Hint, IReadOnlyList<TaskLine> Tasks);

    /// <summary>The priority matrix of open tasks: Do now, Plan it, Quick or hand over, Later.</summary>
    public IReadOnlyList<Box> PriorityMatrix()
    {
        var open = Tasks.Where(t => !t.Done).ToList();
        return [.. Matrix.Boxes.Select(b => new Box(Matrix.Title(b), Matrix.Hint(b), [.. open.Where(t => Matrix.BoxOf(t, Today) == b).Take(25).Select(Line)]))];
    }

    /// <summary>Tasks waiting on someone outside, longest first, with whether a chase is due.</summary>
    public IReadOnlyList<object> WaitingOn() =>
        [.. Tasks.Where(Waiting.IsWaiting).OrderByDescending(t => Waiting.DaysWaiting(t, Today))
            .Select(t => new { t.Id, t.Title, Who = t.WaitingFor, Since = t.WaitingSince is { } s ? D(s) : null, Days = Waiting.DaysWaiting(t, Today), ChaseDue = Waiting.DueANudge(t, Today) })];

    /// <summary>The next fourteen days: meetings, tasks due, how busy each day is, and clashes.</summary>
    public IReadOnlyList<object> TwoWeeks()
    {
        var today = Today;
        var meetings = Meetings(today, today.AddDays(13));
        var tasks = Tasks.Where(t => !t.Done && t.Due is { } d && d >= today && d < today.AddDays(14)).ToList();
        return [.. Enumerable.Range(0, 14).Select(i => today.AddDays(i)).Select(day => (object)new
        {
            Date = D(day),
            Meetings = meetings.Where(m => m.Date == D(day)).ToList(),
            Due = tasks.Where(t => t.Due == day).Select(Line).ToList(),
        })];
    }

    /// <summary>What needs fixing in the diaries over the days asked (default 14).</summary>
    public IReadOnlyList<object> DiaryFlags(int days = 14) =>
        [.. Core.Calendar.Diaries.Check(store.ListEvents(Today, Today.AddDays(days)), Diaries, Today, Today.AddDays(days))
            .Select(f => new { Date = D(f.Date), Kind = f.Kind.ToString(), f.Text, Meetings = f.Events.Select(e => new { e.Id, e.Title, Start = T(e.Start) }) })];

    // Only the mailboxes the person shares with assistants: a private one's senders and subjects stay private too.
    private IReadOnlyList<MailAccount> Shared() => AssistantMail.Visible(store.ListMailAccounts());

    private List<MailSummary> Inbox()
    {
        var inbox = new List<MailSummary>();
        foreach (var account in Shared())
            if (store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Inbox) is { } folder)
                inbox.AddRange(store.ListMailSummaries(account.Id, folder.Path, 200));
        return inbox;
    }

    /// <summary>The inbox by triage group, unanswered first, with each mail's id for read_mail or a reply.</summary>
    public IReadOnlyList<object> Triage(int each = 15)
    {
        var learned = Setting<TriageLearning>("triage-learned");
        var groups = Core.Mail.Triage.Groups(Setting<TriageSettings>("triage-groups").Own, Setting<bool?>(Core.Layout.PaSwitch.SettingName) == true);
        var inbox = Inbox().Where(m => !m.Answered).OrderByDescending(m => m.Date).ToList();
        return [.. groups.Select(g => (object)new
        {
            Group = g.Name,
            Mail = inbox.Where(m => (Core.Mail.Triage.Current(m, groups) ?? Core.Mail.Triage.Suggest(m, learned, [], groups)) == g.Keyword).Take(each)
                .Select(m => new { Account = m.AccountId, m.Folder, m.Uid, From = m.From?.Name ?? m.From?.Address, m.Subject, Date = m.Date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), Sorted = Core.Mail.Triage.Current(m, groups) is not null }),
        })];
    }

    /// <summary>Card spends: receipts still to get in, spends that look like the other company's, and budgets this month.</summary>
    public object Spends()
    {
        var cards = Setting<CardSettings>("cards");
        var entries = store.ListEntries(Today.AddDays(-60), Today);
        var companies = Setting<CompanySettings>("companies");
        return new
        {
            Receipts = Cards.ReceiptsDue(cards, entries, Now).Take(30).Select(r => new { r.Entry.Id, Date = D(r.Entry.Date), r.Entry.Party, r.Entry.AsOnStatement, Amount = Money.Show(r.Entry.Amount, MoneyCurrency.Of(r.Entry, companies)), Card = r.Card?.Name, Clock = Cards.Clock(r) }),
            WrongCompany = Cards.WrongCompanies(entries.Where(e => e.Date > Today.AddDays(-31)), entries, companies, Setting<ShopSettings>(Shops.SettingName)).Select(w => new { w.Entry.Id, w.Entry.Party, w.Entry.AsOnStatement, Amount = Money.Show(w.Entry.Amount, MoneyCurrency.Of(w.Entry, companies)), w.Why }),
            Budgets = Cards.Budgets(cards, entries, Today, companies).Select(b => new { b.Title, Spent = Money.Show(b.Spent, b.Currency), Monthly = Money.Show(b.Budget.Monthly, b.Currency), b.Over }),
        };
    }

    /// <summary>The facts the summary and agenda are written from.</summary>
    private BriefFacts Facts()
    {
        var decision = Core.Mail.Triage.Decision;
        return new BriefFacts
        {
            Today = Today, Tasks = Tasks, Todos = store.ListTasks(), Events = store.ListEvents(Today.AddDays(-7), Today.AddDays(BriefFacts.DaysAhead)), Diaries = Diaries,
            Documents = store.List(), Entries = store.ListEntries(Today.AddDays(-60), Today), Cards = Setting<CardSettings>("cards"),
            Decisions = [.. Inbox().Where(m => MailCategories.Has(m, decision) && !m.Answered)], Alerts = Setting<SweepResult>("sweep").Alerts,
            Companies = Setting<CompanySettings>("companies"),
        };
    }

    // Prepared actions

    public sealed record Prepared(string Id, string Kind, string Title, string Message);

    private Prepared Keep(AssistantProposal proposal)
    {
        if (Proposals.Check(proposal) is { } problem)
            throw new ArgumentException(problem);
        // Added to the list as it is now, in one go: the app, or another assistant, may be changing it at the same moment.
        store.ChangeSetting<List<AssistantProposal>>("assistant-proposals", now => [.. Proposals.With(now ?? [], proposal)]);
        AssistantSignal.Touch(store, "proposals", clock);
        return new Prepared(proposal.Id, proposal.Kind.ToString(), proposal.Title,
            "It waits in Ignis, on Overview under Waiting for you to confirm, for the user to Confirm or Decline. Nothing has happened yet.");
    }

    private AssistantProposal New(ProposalKind kind, string title, string? why) =>
        new() { Id = AssistantProposal.NewId(), Kind = kind, From = Who, Title = title.Trim(), Why = string.IsNullOrWhiteSpace(why) ? null : why.Trim(), Created = clock.GetUtcNow() };

    /// <summary>A task to add, as the add box reads it ("Book Sam's train Friday @Sam #York").</summary>
    public Prepared ProposeTask(string line, string? why) => Keep(New(ProposalKind.Task, "Add the task: " + line.Trim(), why) with { TaskLine = line.Trim() });

    /// <summary>A meeting to move to another day or time.</summary>
    public Prepared ProposeMove(string meeting, string date, string start, string? end, string? why)
    {
        var found = store.ListEvents(Today.AddDays(-1), Today.AddDays(60)).FirstOrDefault(e => e.Id == meeting.Trim())
            ?? throw new ArgumentException("No meeting has that id. Use my_day, two_weeks or diary_flags to find it.");
        if (!DateOnly.TryParseExact(date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            throw new ArgumentException("Give the date as yyyy-MM-dd.");
        TimeOnly? Time(string? text, string what) => string.IsNullOrWhiteSpace(text) ? null
            : TimeOnly.TryParseExact(text.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : throw new ArgumentException($"Give the {what} as HH:mm.");
        var from = Time(start, "start")!.Value;
        var to = Time(end, "end") ?? (found.End is { } e && found.Start is { } s ? from.Add(e - s) : CalendarEvents.EndOf(from));
        return Keep(New(ProposalKind.MoveMeeting, $"Move {found.Title} to {day.ToString("ddd d MMM", CultureInfo.InvariantCulture)} at {T(from)}", why)
            with { EventId = found.Id, NewDate = day, NewStart = from, NewEnd = to });
    }

    /// <summary>A reply to a mail in the inbox, to open in Mail on Confirm.</summary>
    public Prepared DraftReply(string account, string folder, uint uid, string body, string? why)
    {
        var mail = (Shared().Any(a => a.Id == account) ? store.ListMailSummaries(account, folder, 500) : []).FirstOrDefault(m => m.Uid == uid)
            ?? throw new ArgumentException("That mail isn't there. Use triage or search_mail to find it.");
        var subject = mail.Subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) ? mail.Subject : "Re: " + mail.Subject;
        return Keep(New(ProposalKind.Reply, $"Reply to {mail.From?.Name ?? mail.From?.Address}: {mail.Subject}", why)
            with { To = mail.From?.Address, Subject = subject, Body = body, ReplyToAccount = account, ReplyToFolder = folder, ReplyToUid = uid });
    }

    /// <summary>Today's summary, written from what is in Webignite, to open in Mail on Confirm. Words of the assistant's own go first.</summary>
    public Prepared DraftSummary(string? opening, bool weekly)
    {
        var facts = Facts();
        var me = Setting<TeamSettings>("team").Me?.Name ?? "Your assistant";
        var call = Today.AddDays(((int)DayOfWeek.Monday - (int)Today.DayOfWeek + 7) % 7);
        var (subject, body) = weekly ? Briefs.Weekly(facts, me, call) : Briefs.Daily(facts, me);
        if (!string.IsNullOrWhiteSpace(opening))
            body = body.Replace("Hi,\n\n", "Hi,\n\n" + opening.Trim() + "\n\n", StringComparison.Ordinal);
        return Keep(New(ProposalKind.Summary, (weekly ? "The weekly agenda: " : "Today's summary: ") + subject, null) with { Subject = subject, Body = body });
    }

    /// <summary>A chase: a short mail to someone being waited on, or for a receipt.</summary>
    public Prepared DraftChase(string to, string subject, string body, string? why) =>
        Keep(New(ProposalKind.Chase, $"Chase {to}: {subject}", why) with { To = to.Trim(), Subject = subject.Trim(), Body = body });

    public sealed record Morning(string? Date, string? Ran, IReadOnlyList<string> Lines, IReadOnlyList<object> GoneQuiet, IReadOnlyList<object> DiaryProblems,
        IReadOnlyList<object> ReceiptsKept, IReadOnlyList<object> ReceiptsToCheck, IReadOnlyList<string> Problems);

    /// <summary>
    /// Today's morning sweep, as My day's Your morning card shows it: what it sorted, the sent mail gone quiet, the
    /// diary problems, the receipts it kept and the ones to check. Empty lists when it hasn't run today.
    /// </summary>
    public Morning MorningSweep()
    {
        var result = Setting<MorningResult>("morning-sweep");
        if (result.Day != Today)
            return new Morning(null, null, ["The morning sweep hasn't run today. The user can run it from Settings, Reminders and sweeps."], [], [], [], [], []);
        var shared = Shared().Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        result = result with
        {
            Quiet = [.. result.Quiet.Where(q => shared.Contains(q.AccountId))],
            Kept = [.. result.Kept.Where(r => shared.Contains(r.AccountId))],
            ToCheck = [.. result.ToCheck.Where(r => shared.Contains(r.AccountId))],
        };
        var lines = new[] { MorningLines.Sorting(result), MorningLines.Quiet(result), MorningLines.Diary(result), MorningLines.Receipts(result) }.OfType<string>().ToList();
        static object Receipt(ReceiptFound r) => new { Spend = r.Party, Amount = r.Amount, Date = D(r.EntryDate), r.FileName, r.From, r.Why };
        return new Morning(D(result.Day), result.At.ToString("HH:mm", CultureInfo.InvariantCulture), lines,
            [.. result.Quiet.Select(q => new { q.To, Address = q.ToAddress, q.Subject, Sent = D(DateOnly.FromDateTime(q.Sent.LocalDateTime)), q.Days, q.Nudged })],
            [.. result.Diary.Select(d => new { Kind = d.Kind.ToString(), Date = D(d.Date), d.Text, Meetings = d.EventIds })],
            result.KeptUndone ? [] : [.. result.Kept.Select(Receipt)], [.. result.ToCheck.Select(Receipt)], result.Problems);
    }

    public sealed record Friday(string? Date, string? Ran, string? From, IReadOnlyList<string> Lines, IReadOnlyList<object> MissingReceipts,
        IReadOnlyList<object> ReceiptsKept, IReadOnlyList<object> ReceiptsToCheck, IReadOnlyList<object> OtherCompany, IReadOnlyList<object> CategoriesSet,
        IReadOnlyList<object> CategoriesToChoose, IReadOnlyList<object> Budgets, IReadOnlyList<object> OverdueInvoices, IReadOnlyList<object> PaymentsIn,
        IReadOnlyList<string> Problems);

    /// <summary>
    /// The week's Friday reconcile, as My day's card shows it: every card spend since the last one with what is missing,
    /// receipts kept and to check, spends on the other company, categories set and to choose, budgets, overdue
    /// invoices and payments in. Empty lists when it hasn't run in the last week.
    /// </summary>
    public Friday FridayReconcile()
    {
        var result = Setting<FridayResult>("friday-reconcile");
        if (result.At == default || result.Day <= Today.AddDays(-7))
            return new Friday(null, null, null, ["The Friday reconcile hasn't run this week. The user can run it from Settings, Reminders and sweeps."], [], [], [], [], [], [], [], [], [], []);
        var cards = Setting<CardSettings>("cards");
        string? Card(string? id) => Cards.Of(cards, id)?.Name;
        static object Receipt(ReceiptFound r) => new { Spend = r.Party, r.Amount, Date = D(r.EntryDate), r.FileName, r.From, r.Why };
        static object Category(CategoryFix c) => new { Spend = c.Party, c.Amount, Date = D(c.Date), c.Before, Suggested = c.Category, c.Why };
        return new Friday(D(result.Day), result.At.ToString("HH:mm", CultureInfo.InvariantCulture), D(result.From), FridayLines.All(result, cards),
            [.. result.Spends.Where(s => s.Missing).Select(s => new { Spend = s.Party, s.Amount, Date = D(s.Date), Card = Card(s.CardId), Company = CompanyName(s.CompanyId) })],
            result.KeptUndone ? [] : [.. result.Kept.Select(Receipt)], [.. result.ToCheck.Select(Receipt)],
            [.. FridayLines.OtherCompany(result).Select(f => new { Spend = f.Party, f.Amount, Date = D(f.Date), Now = CompanyName(f.From), ShouldBe = f.ShouldBeName, f.Why })],
            result.CategoriesUndone ? [] : [.. result.CategoriesSet.Select(Category)], [.. FridayLines.ToChoose(result).Select(Category)],
            [.. result.Budgets.Select(b => new { b.Title, b.Spent, b.Monthly, b.Over, b.Near })],
            [.. result.Overdue.Select(o => new { o.Customer, o.Number, o.Amount, o.Currency, o.Company, DaysOverdue = o.Days })],
            [.. result.Payments.Select(p => new { p.Party, p.Amount, Date = D(p.Date), p.Note, Company = CompanyName(p.CompanyId) })],
            result.Problems);
    }

    public sealed record MonthEndRead(string? Month, string? Ran, IReadOnlyList<string> Lines, IReadOnlyList<object> Packs, IReadOnlyList<object> MissingReceipts,
        IReadOnlyList<object> OtherCompany, IReadOnlyList<object> CategoriesSet, IReadOnlyList<object> CategoriesToChoose, IReadOnlyList<string> Problems);

    /// <summary>
    /// The last month-end, as My day's card shows it: each company's pack (folder, totals, receipts, bills,
    /// statements, the accountant), the receipts still missing, spends on the other company and categories set and to
    /// choose. Empty lists when it hasn't run.
    /// </summary>
    public MonthEndRead MonthEnd()
    {
        var result = Setting<MonthEndResult>("month-end");
        if (result.At == default)
            return new MonthEndRead(null, null, ["The month-end hasn't run yet. The user can run it from Settings, Reminders and sweeps."], [], [], [], [], [], []);
        var cards = Setting<CardSettings>("cards");
        var companies = Setting<Webignite.Core.People.CompanySettings>("companies");
        string? Card(string? id) => Cards.Of(cards, id)?.Name;
        static object Category(CategoryFix c) => new { Spend = c.Party, c.Amount, Date = D(c.Date), c.Before, Suggested = c.Category, c.Why };
        return new MonthEndRead(Webignite.Core.Alerts.MonthEnd.ShowLast(result.Month), result.At.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            MonthEndLines.All(result, cards, companies),
            [.. result.Packs.Select(p => new
            {
                Company = p.Name, p.Folder, CardSpends = p.Spends, p.Total, p.Receipts, ReceiptsMissing = p.Missing, p.Bills, p.Statements,
                PersonalTotal = p.PersonalTotal, Files = new[] { p.Summary, p.Sheet, p.PersonalSheet, p.Zip }.OfType<string>().ToList(),
                Accountant = Webignite.Core.People.WhoFor.Of(companies, p.CompanyId)?.AccountantName,
            })],
            [.. result.Spends.Where(s => s.Missing).Select(s => new { Spend = s.Party, s.Amount, Date = D(s.Date), Card = Card(s.CardId), Company = CompanyName(s.CompanyId) })],
            [.. MonthEndLines.OtherCompany(result).Select(f => new { Spend = f.Party, f.Amount, Date = D(f.Date), Now = CompanyName(f.From), ShouldBe = f.ShouldBeName, f.Why })],
            result.CategoriesUndone ? [] : [.. result.CategoriesSet.Select(Category)], [.. MonthEndLines.ToChoose(result).Select(Category)],
            result.Problems);
    }

    /// <summary>What still waits for the person, so the same thing isn't prepared twice.</summary>
    public IReadOnlyList<object> StillWaiting() =>
        [.. List<AssistantProposal>("assistant-proposals").Select(p => new { p.Id, Kind = p.Kind.ToString(), p.Title, p.From, Created = p.Created.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) })];
}
