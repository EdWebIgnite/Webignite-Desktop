using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using Webignite.Core.Alerts;
using Webignite.Core.Finance;
using Webignite.Core.People;
using Webignite.Data;

namespace Webignite.Desktop;

/// <summary>
/// The month-end (<see cref="MonthEnd"/>): once a month, on the first working day at 09:00 unless changed, for the month
/// just ended. It sets the categories a shop's past makes sure and lists the rest and the spends on the wrong company,
/// then makes each company's pack in its folder (<c>Month-end/2026-11 November</c>): every card spend's receipt, the
/// month's bills and card statements copied in (originals never moved or deleted; a copy no longer wanted is taken out,
/// other files there are left alone), the
/// spends sheet, the personal spending sheet and a one-page summary PDF (<c>Webignite.Tools</c>, only read when it
/// runs), with the receipts and bills zipped when they are small enough to attach. What it did is kept (setting
/// <c>month-end</c>) for My day's card, Overview and the connector. Runs from <see cref="BackgroundJobs"/>' minute;
/// the reading and copying run off the screen's thread. Nothing is sent, paid or written to Xero: the chases and the
/// accountant's mails only open in Mail.
/// </summary>
public sealed class MonthEndRunner(AppServices services)
{
    private Task? running;

    /// <summary>The result changed: the card and Overview show it again.</summary>
    public event Action? Changed;

    public bool IsRunning => running is { IsCompleted: false };

    /// <summary>The minute's look: runs it when due, else tells a result still waiting to be told once the quiet ends.</summary>
    public void Tick(DateTimeOffset now)
    {
        // Each company's pack for its accountant is someone else's admin: one of the personal assistant tools.
        if (IsRunning || !services.Settings.PaTools)
            return;
        if (tries.MayRun(now) && MonthEnd.Covering(services.Settings.MonthEnd, services.Settings.MonthEndLast, now) is { } month)
        {
            running = RunAsync(now, month, byHand: false);
            running.Forget("Running the month-end");
            return;
        }
        TellIfReady(now);
    }

    /// <summary>"Run now for last month": runs it again for the month just ended, whatever ran before.</summary>
    public Task RunNowAsync()
    {
        if (IsRunning)
            return running!;
        var now = DateTimeOffset.Now;
        running = RunAsync(now, MonthEnd.LastMonth(DateOnly.FromDateTime(now.LocalDateTime)), byHand: true);
        return running;
    }

    private readonly RunTries tries = new();

    // One that fails by itself is tried again later: the month isn't marked as done after all.
    private async Task RunAsync(DateTimeOffset now, DateOnly month, bool byHand)
    {
        var before = services.Settings.MonthEndLast;
        try
        {
            await RunOnceAsync(now, month, byHand);
            tries.Worked();
        }
        catch
        {
            if (!byHand && tries.Failed(now))
                services.Settings.MonthEndLast = before;
            throw;
        }
    }

    private async Task RunOnceAsync(DateTimeOffset now, DateOnly month, bool byHand)
    {
        var settings = services.Settings.MonthEnd;
        // Marked first, so a run that fails isn't tried again every minute.
        if (services.Settings.MonthEndLast is not { } last || last < month)
            services.Settings.MonthEndLast = month;
        var looked = await Task.Run(() => Look(settings, month));
        var result = Tidy(new MonthEndResult { Month = month, Day = DateOnly.FromDateTime(now.LocalDateTime), At = now, Told = byHand }, settings, looked);
        (IReadOnlyList<MonthPack> Packs, IReadOnlyList<string> Problems)? packs = settings.Pack ? await Task.Run(() => MakePacks(settings, month, makePdf: true)) : null;
        result = Finish(result, settings, packs);
        services.Settings.MonthEndResult = result;
        Changed?.Invoke();
        TellIfReady(now);
    }

    /// <summary>
    /// The demo's month-end, as if it ran at <paramref name="at"/> for <see cref="Webignite.Core.Demo.DemoData.MonthEndMonth"/>:
    /// the packs are made in the demo's own data folder, all but the summary PDFs, which are made when first opened so
    /// nothing heavy loads at start.
    /// </summary>
    public void SeedDemo(DateTimeOffset at, DateOnly month)
    {
        var settings = services.Settings.MonthEnd;
        var result = Tidy(new MonthEndResult { Month = month, Day = DateOnly.FromDateTime(at.LocalDateTime), At = at, Told = true }, settings, Look(settings, month));
        services.Settings.MonthEndResult = Finish(result, settings, MakePacks(settings, month, makePdf: false));
        services.Settings.MonthEndLast = month;
    }

    private sealed record Looked(IReadOnlyList<WrongCompany>? Companies, IReadOnlyList<(MoneyEntry Spend, CategorySuggestion? Suggestion)>? Categories);

    // Reads the store only, so it runs off the screen's thread.
    private Looked Look(MonthEndSettings settings, DateOnly month)
    {
        if (!settings.Tidy)
            return new Looked(null, null);
        var end = month.AddMonths(1).AddDays(-1);
        var history = services.Store.ListEntries(month.AddDays(-365), end);
        var spends = MonthSpends(history, month);
        var shops = services.Settings.Shops;
        return new Looked(Cards.WrongCompanies(spends, history, services.Settings.Companies, shops),
            [.. spends.Where(CategorySuggestions.Needs).Select(s => (s, CategorySuggestions.Suggest(s, history, shops)))]);
    }

    private static List<MoneyEntry> MonthSpends(IEnumerable<MoneyEntry> entries, DateOnly month) =>
        [.. entries.Where(e => e.Kind == EntryKind.Expense && e.CardId is not null && e.Date >= month && e.Date < month.AddMonths(1))
            .OrderBy(e => e.Date).ThenBy(e => e.Id, StringComparer.Ordinal)];

    // Sets the sure categories (on the screen's thread) before the packs are made, so the spends sheet has them.
    private MonthEndResult Tidy(MonthEndResult result, MonthEndSettings settings, Looked looked)
    {
        if (looked.Companies is { } companies)
            result = result with
            {
                OtherCompany = [.. companies.Select(w => new CompanyFlag
                {
                    EntryId = w.Entry.Id, Date = w.Entry.Date, Party = w.Entry.Party, Original = w.Entry.Original, Amount = w.Entry.Amount, From = w.Entry.CompanyId, ShouldBe = w.ShouldBe,
                    ShouldBeName = WhoFor.Of(services.Settings.Companies, w.ShouldBe)?.Name ?? w.ShouldBe, Why = w.Why,
                })],
            };
        if (looked.Categories is { } categories)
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
                if (suggestion is { Sure: true } && SetCategory(spend.Id, spend.Date, suggestion.Category, onlyIfNeeded: true))
                    set.Add(fix);
                else
                    choose.Add(fix);
            }
            result = result with { CategoriesSet = set, CategoriesToChoose = choose };
        }
        return result with { TidyChecked = settings.Tidy };
    }

    private MonthEndResult Finish(MonthEndResult result, MonthEndSettings settings, (IReadOnlyList<MonthPack> Packs, IReadOnlyList<string> Problems)? packs) =>
        Refreshed(result with
        {
            PackMade = packs is not null,
            Packs = packs?.Packs ?? [],
            Problems = [.. result.Problems, .. packs?.Problems ?? []],
            MissingChecked = settings.Missing,
            AccountantReady = settings.Accountant && packs is not null,
        });

    /// <summary>The companies a pack is made for: each set up, or one for every spend when there are none.</summary>
    private IReadOnlyList<(string? Id, string Name, Company? Company)> PackCompanies()
    {
        var companies = services.Settings.Companies.Companies;
        return companies.Count == 0 ? [(null, "All spends", null)] : [.. companies.Select(c => ((string?)c.Id, c.Name, (Company?)c))];
    }

    /// <summary>
    /// Where a company's packs go: the folder set for it in Settings; else, off the demo, its folder among the client
    /// folders when one has its name; else <c>Companies/{name}</c> in Webignite's data folder.
    /// </summary>
    public string CompanyFolder(Company? company, string name)
    {
        if (company is not null && services.Settings.FolderOf(company) is { } own)
            return own;
        if (!services.IsDemo && Webignite.Core.Files.ClientFolders.Find([name], Files.FileOps.ClientFolderChoices(services.Settings.Files)) is { Fit: Webignite.Core.Files.ClientFolders.Fit.Sure, Folder: { } found })
            return found;
        return Path.Combine(DataPaths.Root(), "Companies", MonthEnd.SafeName(name, "Company"));
    }

    // Copies and writes files, so it runs off the screen's thread.
    private (IReadOnlyList<MonthPack> Packs, IReadOnlyList<string> Problems) MakePacks(MonthEndSettings settings, DateOnly month, bool makePdf)
    {
        var entries = services.Store.ListEntries(month, month.AddMonths(1).AddDays(-1));
        var bills = services.Store.ListSupplierBills();
        var packs = new List<MonthPack>();
        var problems = new List<string>();
        foreach (var (id, name, company) in PackCompanies())
        {
            try
            {
                packs.Add(MakePack(settings, month, id, name, company, entries, bills, makePdf, problems));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                AppLog.Write($"Making the month-end pack for {name}", e);
                problems.Add($"Couldn't make {name}'s pack: {e.Message}");
            }
        }
        return (packs, problems);
    }

    private MonthPack MakePack(MonthEndSettings settings, DateOnly month, string? id, string name, Company? company,
        IReadOnlyList<MoneyEntry> entries, IReadOnlyList<SupplierBill> allBills, bool makePdf, List<string> problems)
    {
        var cards = services.Settings.Cards;
        var shops = services.Settings.Shops;
        var folder = MonthEnd.PackFolder(CompanyFolder(company, name), month);
        var spends = MonthEnd.SpendsFor(entries, id, month);
        var bills = MonthEnd.BillsFor(allBills, id, month);
        var statements = MonthEnd.StatementsFor(services.Settings.CardStatements, cards, id, month);

        var wanted = new List<PackItem>();
        var receiptOf = new List<(string EntryId, int Index)>();
        var notHere = 0;
        foreach (var spend in spends.Where(s => s.Receipt is not null))
        {
            if (services.Receipts.PathOf(spend) is not { } path)
            {
                notHere++;
                continue;
            }
            receiptOf.Add((spend.Id, wanted.Count));
            wanted.Add(new PackItem(MonthEnd.ReceiptsFolder, MonthEnd.ReceiptName(spend, spend.Receipt!.FileName, shops), path));
        }
        var billFiles = 0;
        foreach (var bill in bills)
            if (services.Receipts.PathOf(bill) is { } path)
            {
                wanted.Add(new PackItem(MonthEnd.BillsFolder, MonthEnd.BillName(bill, bill.Receipt!.FileName), path));
                billFiles++;
            }
        var statementNames = new List<string>();
        foreach (var statement in statements)
            if (CardStatementKeeping.PathOf(statement) is { } path)
            {
                var item = new PackItem(MonthEnd.StatementsFolder, MonthEnd.StatementName(Cards.Of(cards, statement.CardId)?.Name, statement.FileName), path);
                wanted.Add(item);
                statementNames.Add(item.Name);
            }
        if (notHere > 0)
            problems.Add($"{name}: {Webignite.Core.Wording.Count(notHere, "receipt")} recorded but not on this PC, so not in the pack.");

        var items = MonthEnd.Unique(wanted);
        Directory.CreateDirectory(folder);
        // What an earlier run put here for a spend since moved to another company, or taken off, is taken out again: these
        // are copies, and the receipts themselves stay with their spends.
        var earlier = services.Settings.MonthEndResult is { } last && last.Month == month
            ? last.Packs.FirstOrDefault(p => p.CompanyId == id && p.Folder == folder)?.Files ?? [] : [];
        foreach (var gone in MonthEnd.NoLongerWanted(items, earlier).Select(g => Path.Combine(folder, g)).Where(File.Exists))
            File.Delete(gone);
        var existing = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f)).ToList();
        // One there under the same name but not the same file, such as a receipt that was replaced, is copied again.
        var replaced = items.Where(i => Replaced(i.Source, Path.Combine(folder, i.Folder, i.Name))).Select(i => i.Relative).ToList();
        var plan = MonthEnd.PlanCopies(items, existing.Select(e => e.Replace('\\', '/')).Except(replaced, StringComparer.OrdinalIgnoreCase));
        foreach (var item in plan.Copy)
        {
            var target = Path.Combine(folder, item.Folder, item.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(item.Source, target, overwrite: true);
        }

        var receiptNames = receiptOf.ToDictionary(r => r.EntryId, r => items[r.Index].Name, StringComparer.Ordinal);
        File.WriteAllText(Path.Combine(folder, MonthEnd.SheetName(month)), MonthEnd.SpendsSheet(spends, cards, receiptNames, shops), Encoding.UTF8);
        File.WriteAllText(Path.Combine(folder, MonthEnd.PersonalSheetName(month)), Cards.PersonalSheet(cards, spends, month, shops), Encoding.UTF8);

        var (cardTotals, categoryTotals) = MonthEnd.Totals(spends, cards);
        var personal = spends.Where(s => s.Category == Cards.Personal).ToList();
        var pack = new MonthPack
        {
            CompanyId = id, Name = name, Folder = folder, Spends = spends.Count, Total = spends.Sum(s => s.Amount), Cards = cardTotals, Categories = categoryTotals,
            Receipts = receiptOf.Count, Missing = spends.Count(s => MonthEnd.NeedsReceipt(s) && s.Receipt is null), Bills = billFiles, Statements = statementNames.Count,
            Personal = personal.Count, PersonalTotal = personal.Sum(p => p.Amount), Copied = plan.Copy.Count, Skipped = plan.Skip.Count,
            Summary = MonthEnd.SummaryName(month), Sheet = MonthEnd.SheetName(month), PersonalSheet = MonthEnd.PersonalSheetName(month),
            SummaryToMake = !makePdf, Files = [.. items.Select(i => i.Relative)],
        };
        if (makePdf)
        {
            var (title, subtitle, sections) = MonthEnd.Summary(pack, month, spends, cards, bills, statementNames, DateOnly.FromDateTime(DateTime.Today), shops);
            File.WriteAllBytes(Path.Combine(folder, pack.Summary), SummaryPdf(title, subtitle, sections));
        }
        if (!settings.Accountant)
            return pack;
        var others = MonthEnd.NotTheirs(items, existing);
        if (others.Count > 0)
            problems.Add($"{name}: {Webignite.Core.Wording.Count(others.Count, "file")} in the pack's folder {(others.Count == 1 ? "isn't" : "aren't")} for this month's spends or bills, so {(others.Count == 1 ? "it isn't" : "they aren't")} in the zip: {string.Join(", ", others.Take(3).Select(Path.GetFileName))}{(others.Count > 3 ? " and more" : "")}.");
        return Zip(pack, month, items);
    }

    // A copy has its original's time, so an original written later has replaced it. A copy the person changed is newer,
    // and is left as it is.
    private static bool Replaced(string original, string copy) =>
        File.Exists(copy) && File.GetLastWriteTimeUtc(original) - File.GetLastWriteTimeUtc(copy) > TimeSpan.FromSeconds(2)
            && !File.ReadAllBytes(original).AsSpan().SequenceEqual(File.ReadAllBytes(copy));

    // This month's receipts and bills in one zip beside them, when they are small enough to attach; made again each run.
    private static MonthPack Zip(MonthPack pack, DateOnly month, IReadOnlyList<PackItem> items)
    {
        var zip = Path.Combine(pack.Folder, MonthEnd.ZipName(month));
        var files = items.Where(i => i.Folder is MonthEnd.ReceiptsFolder or MonthEnd.BillsFolder).Select(i => Path.Combine(pack.Folder, i.Folder, i.Name))
            .Where(File.Exists).Order(StringComparer.Ordinal).ToList();
        var bytes = files.Sum(f => new FileInfo(f).Length);
        if (File.Exists(zip))
            File.Delete(zip);
        if (files.Count == 0 || bytes > MonthEnd.AttachLimit)
            return pack with { Bytes = bytes, TooBigToAttach = bytes > MonthEnd.AttachLimit };
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (var file in files)
                archive.CreateEntryFromFile(file, Path.GetRelativePath(pack.Folder, file).Replace('\\', '/'));
        return pack with { Bytes = bytes, Zip = MonthEnd.ZipName(month) };
    }

    // Webignite.Tools is only read from disk when this runs.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[] SummaryPdf(string title, string subtitle, IReadOnlyList<(string Heading, IReadOnlyList<string> Lines)> sections) =>
        Webignite.Tools.MonthEndPdfMaker.Make(title, subtitle, sections);

    /// <summary>The summary PDF made if it is still to make or has gone (the pack is made again, which copies only what is new). Returns the pack as it is now.</summary>
    public async Task<MonthPack?> EnsureSummaryAsync(MonthPack pack)
    {
        if (!pack.SummaryToMake && File.Exists(Path.Combine(pack.Folder, pack.Summary)))
            return pack;
        var result = services.Settings.MonthEndResult;
        var company = services.CompanyOf(pack.CompanyId);
        var problems = new List<string>();
        try
        {
            var made = await Task.Run(() => MakePack(services.Settings.MonthEnd with { Accountant = result.AccountantReady }, result.Month, pack.CompanyId, pack.Name, company,
                services.Store.ListEntries(result.Month, result.Month.AddMonths(1).AddDays(-1)), services.Store.ListSupplierBills(), makePdf: true, problems));
            Change(r => r with { Packs = [.. r.Packs.Select(p => p.CompanyId == pack.CompanyId ? made : p)], Problems = [.. r.Problems.Union(problems)] });
            return made;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"Making the month-end summary for {pack.Name}", e);
            return null;
        }
    }

    /// <summary>The result with the month's spends read again from the money page: a receipt or category added elsewhere shows.</summary>
    public MonthEndResult Refreshed(MonthEndResult result) =>
        result.At == default ? result
            : result with { Spends = [.. MonthSpends(services.Store.ListEntries(result.Month, result.Month.AddMonths(1).AddDays(-1)), result.Month).Select(ReconcileSpend.Of)] };

    /// <summary>Tells "Your month-end is ready" once, when it ran by itself, outside quiet hours.</summary>
    private void TellIfReady(DateTimeOffset now)
    {
        var result = services.Settings.MonthEndResult;
        if (result.Told || result.Dismissed || result.At == default || result.Day != DateOnly.FromDateTime(now.LocalDateTime)
            || Sweeps.IsQuiet(services.Settings.Sweep, services.Settings.Diaries, now))
            return;
        services.Settings.MonthEndResult = result with { Told = true };
        services.Notify("Your month-end is ready", MonthEndLines.Note(result, services.Settings.Cards, services.Settings.Companies), () => services.Go.MyTasks());
    }

    /// <summary>Whether the card shows: it ran, and wasn't dismissed.</summary>
    public static bool Shows(MonthEndResult result) => result.At != default && !result.Dismissed;

    // What the card's buttons do, each on the result and the spends as stored now.

    private void Change(Func<MonthEndResult, MonthEndResult> change)
    {
        services.Settings.MonthEndResult = Refreshed(change(services.Settings.MonthEndResult));
        Changed?.Invoke();
    }

    public void Refresh() => Change(r => r);

    /// <summary>Dismissed: the card goes until the next month's run.</summary>
    public void Dismiss() => Change(r => r with { Dismissed = true });

    /// <summary>Puts back the categories this month-end set by itself, where they haven't been changed since.</summary>
    public void UndoCategories()
    {
        var result = services.Settings.MonthEndResult;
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

    private bool SetCategory(string entryId, DateOnly date, string category, bool onlyIfNeeded)
    {
        if (services.Store.ListEntries(date, date).FirstOrDefault(e => e.Id == entryId) is not { } now || (onlyIfNeeded && !CategorySuggestions.Needs(now)))
            return false;
        services.Store.SaveEntry(now with { Category = category });
        return true;
    }

    /// <summary>Opens one chase in Mail to a card holder for the month's missing receipts (as the Friday reconcile's). Returns a problem, or null; nothing is sent.</summary>
    public string? DraftReceiptChase(ReceiptChaseGroup group) => services.FridayReconcile.DraftReceiptChase(group);

    /// <summary>Opens the pack's folder on the Files page, making the summary first if it is still to make. Returns a problem, or null.</summary>
    public async Task<string?> OpenFolderAsync(MonthPack pack)
    {
        if (!Directory.Exists(pack.Folder))
            return "That folder isn't there any more. Run the month-end again from Settings to make it.";
        await EnsureSummaryAsync(pack);
        services.Go.Folder(pack.Folder);
        return null;
    }

    /// <summary>
    /// Opens the mail to the company's accountant in Mail: the month's pack is ready, its totals and what is missing,
    /// with the summary PDF and spends sheet attached (and the zip when small enough). Returns a problem, or null;
    /// nothing is sent.
    /// </summary>
    public async Task<string?> DraftForAccountantAsync(MonthPack pack)
    {
        if (services.Drafts.EverydayMailbox is not { } mailbox)
            return MailDrafts.NoMailbox;
        if (!Directory.Exists(pack.Folder))
            return "That pack's folder isn't there any more. Run the month-end again from Settings to make it.";
        var ready = await EnsureSummaryAsync(pack) ?? pack;
        var result = services.Settings.MonthEndResult;
        var company = services.CompanyOf(ready.CompanyId);
        var missing = result.Spends.Where(s => s.Missing && s.CompanyId == ready.CompanyId).ToList();
        var (subject, body) = MonthEnd.AccountantMail(ready, result.Month, missing, company?.AccountantName, services.Me().Name, services.Settings.Shops);
        var attachments = new[] { ready.Summary, ready.Sheet, ready.Zip }.OfType<string>()
            .Select(name => Path.Combine(ready.Folder, name)).Where(File.Exists)
            .Select(path => new Webignite.Core.Mail.OutgoingAttachment(Path.GetFileName(path), new FileInfo(path).Length, FilePath: path)).ToList();
        var opened = services.Drafts.Open(new MailDraft(mailbox, company?.AccountantEmail, subject, body)
        {
            Attachments = attachments,
            NoAddress = $"Type the accountant's address in To, or add it for {ready.Name} in Settings, Companies, Billing.",
        });
        return opened ? null : MailDrafts.AnotherOpen;
    }
}
