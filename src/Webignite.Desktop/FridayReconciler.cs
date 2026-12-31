using Webignite.Core;
using Webignite.Core.Alerts;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Overview;
using Webignite.Data;

namespace Webignite.Desktop;

/// <summary>
/// The Friday reconcile (<see cref="FridayReconcile"/>): once a week at the day and time chosen it goes over every card
/// spend since the last reconcile. It matches receipts in the week's mail again (keeping the sure ones), lists spends
/// that look like the other company's, sets categories its shop's past makes sure (listing the rest), gets a receipt
/// chase ready for each card holder, says how the budgets stand, lists overdue invoices and the payments in, and gets
/// the weekly summary ready. What it did is kept (setting <c>friday-reconcile</c>) for My day's card, Overview and the
/// connector. Runs from <see cref="BackgroundJobs"/>' minute with no page open; the reading runs off the screen's
/// thread. Nothing is sent, paid or written to Xero: chases and the summary only open in Mail.
/// </summary>
public sealed class FridayReconciler(AppServices services)
{
    private Task? running;

    /// <summary>The result changed: the card and Overview show it again.</summary>
    public event Action? Changed;

    public bool IsRunning => running is { IsCompleted: false };

    /// <summary>The minute's look: runs it when due, else tells a result still waiting to be told once the quiet ends.</summary>
    public void Tick(DateTimeOffset now)
    {
        // Card spends and receipts are someone else's admin: one of the personal assistant tools.
        if (IsRunning || !services.Settings.PaTools)
            return;
        if (tries.MayRun(now) && FridayReconcile.Due(services.Settings.FridayReconcile, services.Settings.FridayLastRun, now))
        {
            running = RunAsync(now, byHand: false);
            running.Forget("Running the Friday reconcile");
            return;
        }
        TellIfReady(now);
    }

    /// <summary>"Run the reconcile now": runs it again, whatever ran this week.</summary>
    public Task RunNowAsync()
    {
        if (IsRunning)
            return running!;
        running = RunAsync(DateTimeOffset.Now, byHand: true);
        return running;
    }

    private readonly RunTries tries = new();

    // One that fails by itself is tried again later: the week isn't marked as done after all.
    private async Task RunAsync(DateTimeOffset now, bool byHand)
    {
        var before = services.Settings.FridayLastRun;
        try
        {
            await RunOnceAsync(now, byHand);
            tries.Worked();
        }
        catch
        {
            if (!byHand && tries.Failed(now))
                services.Settings.FridayLastRun = before;
            throw;
        }
    }

    private async Task RunOnceAsync(DateTimeOffset now, bool byHand)
    {
        var settings = services.Settings.FridayReconcile;
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var previous = services.Settings.Friday;
        var from = FridayReconcile.From(services.Settings.FridayLastRun, today);
        var since = previous.At == default ? (DateTimeOffset?)null : previous.At;
        // Marked first, so a run that fails isn't tried again every minute.
        services.Settings.FridayLastRun = today;
        if (settings.Receipts)
            await ReceiptFinding.FetchAsync(services, new DateTimeOffset(from.AddDays(-Cards.ReceiptDaysNear).ToDateTime(TimeOnly.MinValue), now.Offset));
        var looked = await Task.Run(() => Look(settings, now, from, since, readPdf: true));
        var result = Keep(new FridayResult { Day = today, At = now, From = from, Told = byHand }, settings, looked);
        services.Settings.Friday = result;
        Changed?.Invoke();
        TellIfReady(now);
    }

    /// <summary>
    /// The demo's reconcile, as if it ran at 15:00 on the last Friday (today on a Friday), over the demo's spends and
    /// mail. PDFs aren't read, so nothing heavy is loaded.
    /// </summary>
    public void SeedDemo(DateTimeOffset at)
    {
        var day = DateOnly.FromDateTime(at.LocalDateTime);
        var settings = services.Settings.FridayReconcile;
        var from = FridayReconcile.From(null, day);
        var looked = Look(settings, at, from, null, readPdf: false);
        services.Settings.Friday = Keep(new FridayResult { Day = day, At = at, From = from, Told = true }, settings, looked);
        services.Settings.FridayLastRun = day;
    }

    /// <summary>What the read-only steps found.</summary>
    private sealed record Looked(
        IReadOnlyList<MoneyEntry> Covered,
        IReadOnlyList<(ReceiptMatch Match, ReceiptFound Found, byte[]? File)>? Receipts,
        IReadOnlyList<WrongCompany>? Companies,
        IReadOnlyList<(MoneyEntry Spend, CategorySuggestion? Suggestion)>? Categories,
        IReadOnlyList<OverdueInvoice>? Overdue,
        IReadOnlyList<PaymentIn>? Payments);

    // Reads the store only (and PDFs' words), so it runs off the screen's thread.
    private Looked Look(FridayReconcileSettings settings, DateTimeOffset now, DateOnly from, DateTimeOffset? since, bool readPdf)
    {
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var history = services.Store.ListEntries(today.AddDays(-365), today);
        var covered = FridayReconcile.Covered(history, from, since, now);
        var shops = services.Settings.Shops;
        IReadOnlyList<(ReceiptMatch, ReceiptFound, byte[]?)>? receipts = null;
        if (settings.Receipts)
        {
            var waiting = Cards.ReceiptsDue(services.Settings.Cards, covered, now).Select(d => d.Entry).ToList();
            receipts = ReceiptFinding.Find(services, waiting, new DateTimeOffset(from.AddDays(-Cards.ReceiptDaysNear).ToDateTime(TimeOnly.MinValue), now.Offset), readPdf);
        }
        var companies = settings.Companies ? Cards.WrongCompanies(covered, history, services.Settings.Companies, shops) : null;
        var categories = settings.Categories
            ? covered.Where(CategorySuggestions.Needs).Select(s => (s, CategorySuggestions.Suggest(s, history, shops))).ToList()
            : null;
        IReadOnlyList<OverdueInvoice>? overdue = null;
        IReadOnlyList<PaymentIn>? payments = null;
        if (settings.MoneyIn)
        {
            var companyNames = services.Settings.Companies;
            overdue = [.. Chasers.Find(services.Documents.List(DocumentKind.Invoice), today).Where(c => c.Kind == ChaseKind.Reminder)
                .Select(c => new OverdueInvoice(c.Stored.Id, c.Stored.Document.CompanyId,
                    Webignite.Core.People.WhoFor.Of(companyNames, c.Stored.Document.CompanyId)?.Name ?? "", c.Customer, c.Number,
                    Receivables.Outstanding(c.Stored), c.Stored.Document.Currency, c.Days))
                .OrderBy(o => o.Company, StringComparer.CurrentCulture).ThenByDescending(o => o.Days)];
            var start = since ?? new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), now.Offset);
            payments = [.. history.Where(e => e.Kind == EntryKind.Received && ((e.Created > start && e.Created <= now) || (e.Created == default && e.Date >= from)))
                .OrderBy(e => e.Date).Select(e => new PaymentIn(e.Id, e.Date, e.Party, e.Amount, e.Note, e.CompanyId, e.Original))];
        }
        return new Looked(covered, receipts, companies, categories, overdue, payments);
    }

    // Puts what was found into the result, keeping the sure receipts and setting the sure categories now (on the screen's thread).
    private FridayResult Keep(FridayResult result, FridayReconcileSettings settings, Looked looked)
    {
        result = result with { Spends = [.. looked.Covered.Select(ReconcileSpend.Of)] };
        if (looked.Receipts is { } receipts)
        {
            var (kept, check) = ReceiptFinding.Keep(services, receipts);
            result = result with { ReceiptsChecked = true, Kept = kept, ToCheck = check };
        }
        if (looked.Companies is { } companies)
            result = result with { CompaniesChecked = true, OtherCompany = Flags(companies, []) };
        if (looked.Categories is { } categories)
        {
            var (set, choose) = Categorise(categories, autoSet: true);
            result = result with { CategoriesChecked = true, CategoriesSet = set, CategoriesToChoose = choose };
        }
        if (looked.Overdue is { } overdue)
            result = result with { MoneyChecked = true, Overdue = overdue, Payments = looked.Payments ?? [] };
        result = result with { ChaseReady = settings.Chase, SummaryReady = settings.Summary, BudgetsChecked = settings.Budgets };
        return Refreshed(result);
    }

    // The category fixes for spends wanting one: the sure ones set now when autoSet (on the screen's thread), the rest to choose.
    private (List<CategoryFix> Set, List<CategoryFix> Choose) Categorise(IEnumerable<(MoneyEntry Spend, CategorySuggestion? Suggestion)> categories, bool autoSet)
    {
        var set = new List<CategoryFix>();
        var choose = new List<CategoryFix>();
        var shops = services.Settings.Shops;
        foreach (var (spend, suggestion) in categories)
        {
            var fix = new CategoryFix
            {
                EntryId = spend.Id, Date = spend.Date, Party = spend.Party, Original = spend.Original, Amount = spend.Amount, Before = spend.Category,
                Category = suggestion?.Category, Why = suggestion?.Why ?? $"Nothing to go on: {(spend.Party is null ? "this shop" : Shops.Show(spend.Party, shops))} has no earlier spends with a category",
            };
            if (autoSet && suggestion is { Sure: true } && SetCategory(spend.Id, spend.Date, suggestion.Category, onlyIfNeeded: true))
                set.Add(fix);
            else
                choose.Add(fix);
        }
        return (set, choose);
    }

    // The other company flags, keeping which were already moved.
    private List<CompanyFlag> Flags(IEnumerable<WrongCompany> companies, IReadOnlyList<CompanyFlag> before) =>
        [.. companies.Select(w => new CompanyFlag
        {
            EntryId = w.Entry.Id, Date = w.Entry.Date, Party = w.Entry.Party, Original = w.Entry.Original, Amount = w.Entry.Amount, From = w.Entry.CompanyId, ShouldBe = w.ShouldBe,
            ShouldBeName = Webignite.Core.People.WhoFor.Of(services.Settings.Companies, w.ShouldBe)?.Name ?? w.ShouldBe, Why = w.Why,
        }).Concat(before.Where(f => f.Moved)).DistinctBy(f => f.EntryId)];

    /// <summary>
    /// A shop or spelling changed (<see cref="ShopEditing"/>): the week's spends are looked at again with the shops as
    /// they are now, so the card's category, other company and receipt lines follow. Categories now sure are set (with
    /// the line's Undo, unless that was used) and receipts now sure are kept, as the reconcile itself does; the reading
    /// runs off the screen's thread and PDFs aren't read again. Nothing is taken off that was already set or kept.
    /// </summary>
    public async Task RematchAsync()
    {
        var result = services.Settings.Friday;
        if (result.At == default || IsRunning)
            return;
        var now = DateTimeOffset.Now;
        var ids = result.Spends.Select(s => s.EntryId).ToHashSet(StringComparer.Ordinal);
        var shops = services.Settings.Shops;
        var cards = services.Settings.Cards;
        var companySettings = services.Settings.Companies;
        var (history, covered, receipts) = await Task.Run(() =>
        {
            var today = DateOnly.FromDateTime(now.LocalDateTime);
            var history = services.Store.ListEntries(result.Day.AddDays(-365), today);
            var covered = history.Where(e => ids.Contains(e.Id)).ToList();
            List<(ReceiptMatch, ReceiptFound, byte[]?)>? receipts = null;
            if (result.ReceiptsChecked)
            {
                var waiting = Cards.ReceiptsDue(cards, covered, now).Select(d => d.Entry).ToList();
                receipts = ReceiptFinding.Find(services, waiting, new DateTimeOffset(result.From.AddDays(-Cards.ReceiptDaysNear).ToDateTime(TimeOnly.MinValue), now.Offset), readPdf: false);
            }
            return (history, covered, receipts);
        });
        var changed = services.Settings.Friday;
        if (changed.At != result.At)
            return;
        if (changed.CategoriesChecked)
        {
            var wanting = covered.Where(CategorySuggestions.Needs).Select(s => (s, CategorySuggestions.Suggest(s, history, shops))).ToList();
            var (set, choose) = Categorise(wanting, autoSet: !changed.CategoriesUndone);
            changed = changed with
            {
                CategoriesSet = [.. changed.CategoriesSet.Where(c => set.All(n => n.EntryId != c.EntryId)), .. set],
                CategoriesToChoose = choose,
            };
        }
        if (changed.CompaniesChecked)
            changed = changed with { OtherCompany = Flags(Cards.WrongCompanies(covered, history, companySettings, shops), changed.OtherCompany) };
        if (receipts is not null)
        {
            var (kept, check) = ReceiptFinding.Keep(services, changed.KeptUndone ? receipts.Where(r => !r.Item1.Confident) : receipts);
            changed = changed with { Kept = [.. changed.Kept, .. kept], ToCheck = check };
        }
        services.Settings.Friday = Refreshed(changed);
        Changed?.Invoke();
    }

    /// <summary>The result with its spends and budgets read again from the money page: a receipt or category added elsewhere shows.</summary>
    public FridayResult Refreshed(FridayResult result)
    {
        if (result.At == default)
            return result;
        var ids = result.Spends.Select(s => s.EntryId).ToHashSet(StringComparer.Ordinal);
        var spends = ids.Count == 0 ? [] : services.Store.ListEntries(result.Day.AddDays(-45), result.Day).Where(e => ids.Contains(e.Id))
            .OrderBy(e => e.Date).ThenBy(e => e.Id, StringComparer.Ordinal).Select(ReconcileSpend.Of).ToList();
        var month = services.Store.ListEntries(new DateOnly(result.Day.Year, result.Day.Month, 1), result.Day);
        return result with
        {
            Spends = spends,
            Budgets = result.BudgetsChecked ? FridayReconcile.Budgets(services.Settings.Cards, month, result.Day, services.Settings.Companies) : [],
        };
    }

    /// <summary>Tells "Your Friday reconcile is ready" once, when it ran by itself, outside quiet hours.</summary>
    private void TellIfReady(DateTimeOffset now)
    {
        var result = services.Settings.Friday;
        if (result.Told || result.Dismissed || result.At == default || result.Day != DateOnly.FromDateTime(now.LocalDateTime)
            || Sweeps.IsQuiet(services.Settings.Sweep, services.Settings.Diaries, now))
            return;
        services.Settings.Friday = result with { Told = true };
        services.Notify("Your Friday reconcile is ready", FridayLines.Note(result, services.Settings.Cards), () => services.Go.MyTasks());
    }

    /// <summary>Whether the card shows: it ran within the last week and wasn't dismissed.</summary>
    public static bool Shows(FridayResult result, DateOnly today) =>
        result.At != default && !result.Dismissed && result.Day > today.AddDays(-7) && result.Day <= today;

    // What the card's buttons do, each on the result and the spends as stored now.

    private void Change(Func<FridayResult, FridayResult> change)
    {
        services.Settings.Friday = Refreshed(change(services.Settings.Friday));
        Changed?.Invoke();
    }

    /// <summary>Reads the spends again (after a change elsewhere) and tells the card.</summary>
    public void Refresh() => Change(r => r);

    /// <summary>Dismissed: the card goes until next week's run.</summary>
    public void Dismiss() => Change(r => r with { Dismissed = true });

    /// <summary>Takes off the receipts this reconcile kept by itself.</summary>
    public void UndoReceipts()
    {
        var result = services.Settings.Friday;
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

    /// <summary>Moves a spend to the company it looks like it belongs to, on the spend as stored now, with Undo.</summary>
    public void Move(CompanyFlag flag)
    {
        if (services.Store.ListEntries(flag.Date, flag.Date).FirstOrDefault(e => e.Id == flag.EntryId) is not { } now)
            return;
        services.Store.SaveEntry(now with { CompanyId = flag.ShouldBe });
        Change(r => r with { OtherCompany = [.. r.OtherCompany.Select(f => f.EntryId == flag.EntryId ? f with { Moved = true } : f)] });
        services.OfferUndo($"Moved {flag.Party ?? "the spend"} to {flag.ShouldBeName}", () =>
        {
            if (services.Store.ListEntries(flag.Date, flag.Date).FirstOrDefault(e => e.Id == flag.EntryId) is { } then && then.CompanyId == flag.ShouldBe)
                services.Store.SaveEntry(then with { CompanyId = flag.From });
            Change(r => r with { OtherCompany = [.. r.OtherCompany.Select(f => f.EntryId == flag.EntryId ? f with { Moved = false } : f)] });
        });
    }

    /// <summary>Puts back the categories this reconcile set by itself, where they haven't been changed since.</summary>
    public void UndoCategories()
    {
        var result = services.Settings.Friday;
        if (result.CategoriesUndone)
            return;
        foreach (var fix in result.CategoriesSet)
            if (services.Store.ListEntries(fix.Date, fix.Date).FirstOrDefault(e => e.Id == fix.EntryId) is { } now && now.Category == fix.Category)
                services.Store.SaveEntry(now with { Category = fix.Before });
        Change(r => r with { CategoriesUndone = true });
    }

    /// <summary>Use this: sets the suggested category on the spend as stored now, with Undo.</summary>
    public void UseCategory(CategoryFix fix)
    {
        if (fix.Category is not { } category || services.Store.ListEntries(fix.Date, fix.Date).FirstOrDefault(e => e.Id == fix.EntryId) is not { } before)
            return;
        SetCategory(fix.EntryId, fix.Date, category, onlyIfNeeded: false);
        Change(r => r);
        services.OfferUndo($"Set {fix.Party ?? "the spend"} to {category}", () =>
        {
            if (services.Store.ListEntries(fix.Date, fix.Date).FirstOrDefault(e => e.Id == fix.EntryId) is { } then && then.Category == category)
                services.Store.SaveEntry(then with { Category = before.Category });
            Change(r => r);
        });
    }

    private bool SetCategory(string entryId, DateOnly date, string category, bool onlyIfNeeded)
    {
        if (services.Store.ListEntries(date, date).FirstOrDefault(e => e.Id == entryId) is not { } now || (onlyIfNeeded && !CategorySuggestions.Needs(now)))
            return false;
        services.Store.SaveEntry(now with { Category = category });
        return true;
    }

    /// <summary>Opens one chase in Mail to a card holder listing their spends still without a receipt. Returns a problem, or null; nothing is sent.</summary>
    public string? DraftReceiptChase(ReceiptChaseGroup group)
    {
        if (services.Drafts.EverydayMailbox is not { } mailbox)
            return MailDrafts.NoMailbox;
        var cards = services.Settings.Cards;
        var spends = group.Spends.Select(s => (new MoneyEntry { Id = s.EntryId, Kind = EntryKind.Expense, Date = s.Date, Amount = s.Amount, Party = s.Party, CardId = s.CardId },
            Cards.Of(cards, s.CardId))).ToList();
        var (subject, body) = Cards.ChaseAll(spends, group.Holder, services.Me().Name, services.Settings.Companies);
        var opened = services.Drafts.Open(new MailDraft(mailbox, group.Email, subject, body)
        {
            NoAddress = "Type the card holder's address in To, or add it to the card on the Cards tab.",
        });
        return opened ? null : MailDrafts.AnotherOpen;
    }

    /// <summary>Opens a reminder for an overdue invoice in Mail, after checking Xero (no write). Returns what to say; nothing is sent.</summary>
    public async Task<string?> DraftInvoiceChaseAsync(OverdueInvoice overdue)
    {
        if (services.Documents.Get(overdue.DocumentId) is not { } stored)
            return "That invoice isn't there any more.";
        var (message, _) = await Chasing.DraftAsync(services, stored);
        return message;
    }

    /// <summary>The weekly summary for the call after the weekend, with this week's spends, opened in Mail. Returns a problem, or null.</summary>
    public string? DraftSummary()
    {
        var result = Refreshed(services.Settings.Friday);
        var facts = BriefDrafts.Facts(services);
        var spends = FridayReconcile.SummaryLines(result, services.Settings.Cards, services.Settings.Companies);
        return BriefDrafts.Open(services, Briefs.Weekly(facts, services.Me().Name, BriefDrafts.NextCall(facts.Today), spends),
            "The weekly agenda with this week's card spends. Change anything, then Send.");
    }
}
