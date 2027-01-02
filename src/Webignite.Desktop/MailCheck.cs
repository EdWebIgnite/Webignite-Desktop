using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Desktop;

/// <summary>
/// The mail check that runs every few minutes, whether or not the Mail page is open: new mail in every
/// mailbox, mail set to send later, snoozed mail coming back, and the rules on what arrived.
/// </summary>
public sealed class MailCheck(AppServices services)
{
    private bool running;
    private TaskCompletionSource? finishing;

    /// <summary>Done when the check running now is; done already when none is.</summary>
    public Task Running => finishing?.Task ?? Task.CompletedTask;

    // Mail set for later that couldn't go, already told about, so the note isn't shown at every check.
    private readonly HashSet<string> toldNotSent = new(StringComparer.Ordinal);

    /// <summary>A check is done, so there may be new mail: the mailboxes on other pages read theirs again.</summary>
    public event Action? Checked;

    /// <summary>
    /// Checks every mailbox. Returns what went wrong, one line per problem (empty when all went well), or null
    /// when a check was already running.
    /// </summary>
    public async Task<IReadOnlyList<string>?> RunAsync()
    {
        // The demo's mailbox is made up and its mail is already here.
        if (services.IsDemo)
            return [];
        if (running)
            return null;
        running = true;
        finishing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var accounts = services.Store.ListMailAccounts();
            var failed = new List<string>();
            foreach (var account in accounts)
            {
                if (!services.Mail.HasPassword(account))
                {
                    failed.Add($"{account.Address}: password not saved yet");
                    continue;
                }
                await Try(() => services.Mail.SyncAccountAsync(account), e => failed.Add($"{account.Address}: {e}"));
            }
            await services.OnTheirWay.PutInDraftsAsync(accounts);
            await SendScheduled(accounts);
            await WakeSnoozed(accounts);
            await RunRulesOnArrival(accounts, failed);
            return failed;
        }
        finally
        {
            running = false;
            finishing.TrySetResult();
            Checked?.Invoke();
        }
    }

    // A dropped connection or a server's no is a problem to report, never a crash.
    private static async Task<bool> Try(Func<Task> job, Action<string>? onError = null)
    {
        try
        {
            await job();
            return true;
        }
        catch (MailException e)
        {
            onError?.Invoke(e.Message);
            if (onError is null)
                AppLog.Write("Checking mail", e);
            return false;
        }
    }


    /// <summary>Sends mail whose time has come. A draft that has gone from Drafts is dropped with a note.</summary>
    private async Task SendScheduled(IReadOnlyList<MailAccount> accounts)
    {
        if (services.IsDemo)
            return;
        var due = SendLater.Due(services.Settings.SendLater.Scheduled, DateTimeOffset.Now);
        foreach (var item in due)
        {
            var account = accounts.FirstOrDefault(a => a.Id == item.AccountId);
            // Its password was refused a moment ago: it goes when that is put right, and the check says so already.
            if (account is not null && services.Mail.WaitsForPassword(account) is not null)
                continue;
            var drafts = account is null ? null : services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Drafts);
            var sent = false;
            string? mayHaveGone = null;
            IReadOnlyList<MailPerson> wentTo = [];
            // Drafts is read at every check, so a draft missing from it was sent or deleted elsewhere.
            var gone = account is null || drafts is null || !services.Store.KnownMailUids(account.Id, drafts.Path).Contains(item.DraftUid);
            if (!gone)
            {
                try
                {
                    var mime = await services.Mail.GetMessageAsync(account!, drafts!.Path, item.DraftUid);
                    var message = await Task.Run(() => MailReader.Parse(mime));
                    // Another mail at that number (the folder was numbered afresh): the one set is taken as gone.
                    if (!SendLater.IsSame(item, message.MessageId))
                        gone = true;
                    else
                    {
                        message.Date = DateTimeOffset.Now;
                        await services.Mail.SendAsync(account!, message, null, item.DraftUid);
                        sent = true;
                        wentTo = [.. MailService.People(message.To), .. MailService.People(message.Cc), .. MailService.People(message.Bcc)];
                        if (item.Nudge && message.MessageId is { Length: > 0 } id)
                            services.Settings.Waiting = Unanswered.Nudge(services.Settings.Waiting, id, Unanswered.DefaultDays, DateTimeOffset.Now);
                    }
                }
                catch (MailMayHaveGoneException e)
                {
                    // It may have gone: never sent again on its own, or the person could get it twice.
                    AppLog.Write("Sending a mail set for later", e);
                    mayHaveGone = e.Message;
                }
                catch (MailException e)
                {
                    // Not sent (no internet, a refused address, no password): tried again at the next check, and the
                    // person is told the first time, so a mail that can't go isn't taken for gone.
                    AppLog.Write("Sending a mail set for later", e);
                    if (toldNotSent.Add(item.Id))
                        services.ShowNote?.Invoke("A mail set for later hasn't gone yet", $"\"{item.Subject}\" to {item.To}: {e.Message} It will be tried again.", null);
                }
            }
            if (!sent && !gone && mayHaveGone is null)
                continue;
            services.Settings.SendLater = services.Settings.SendLater with
            {
                Scheduled = services.Settings.SendLater.Scheduled.Where(s => s.Id != item.Id).ToList(),
            };
            toldNotSent.Remove(item.Id);
            // Suggested for the next mail, as whoever a mail sent at once goes to is.
            if (wentTo.Count > 0)
                services.RememberMailed(wentTo);
            if (mayHaveGone is not null)
                services.ShowNote?.Invoke("A mail set for later may not have gone", $"\"{item.Subject}\" to {item.To}: {mayHaveGone} It is still in Drafts.", null);
            else
                services.ShowNote?.Invoke(sent ? $"Sent to {item.To}" : "A mail set for later wasn't sent",
                    sent ? $"\"{item.Subject}\" went at {DateTime.Now:HH:mm}, as set." : account is null ? $"\"{item.Subject}\" to {item.To}: its mailbox isn't in Ignis any more." : $"\"{item.Subject}\" was no longer in Drafts.", null);
        }
    }


    /// <summary>
    /// Brings back snoozed mail whose time has come: back to its folder, unread, and at the top of the list.
    /// A snooze whose mail is no longer in the Snoozed folder (moved from a phone, say) is dropped.
    /// </summary>
    private async Task WakeSnoozed(IReadOnlyList<MailAccount> accounts)
    {
        var settings = services.Settings.Snooze;
        var now = DateTimeOffset.Now;
        var due = Snooze.Due(settings.Snoozed, now);
        var done = new HashSet<SnoozedMail>();
        var woken = new List<WokenMail>();
        foreach (var group in due.GroupBy(s => s.AccountId))
        {
            var account = accounts.FirstOrDefault(a => a.Id == group.Key);
            var folders = account is null ? [] : services.Store.ListMailFolders(account.Id);
            var folder = folders.FirstOrDefault(Snooze.IsSnoozeFolder);
            if (account is null || folder is null)
            {
                done.UnionWith(group);
                continue;
            }
            if (!await Try(() => services.Mail.SyncFolderAsync(account, folder.Path)))
                continue;
            var waiting = services.Store.ListMailSummaries(account.Id, folder.Path, 5000);
            foreach (var back in group.GroupBy(s => Snooze.GoesTo(s, folders)?.Path ?? s.BackTo))
            {
                var found = back.Select(s => (Snooze: s, Mail: Snooze.Find(s, waiting))).ToList();
                done.UnionWith(found.Where(f => f.Mail is null).Select(f => f.Snooze));
                var mail = found.Where(f => f.Mail is not null).Select(f => f.Mail!).ToList();
                if (mail.Count == 0)
                    continue;
                var ok = await Try(async () =>
                {
                    var unread = await services.Mail.MarkAsync(account, mail, MailMark.Read, false);
                    await services.Mail.MoveAsync(account, unread.Count == mail.Count ? unread : mail, back.Key);
                });
                if (!ok)
                    continue;
                done.UnionWith(found.Where(f => f.Mail is not null).Select(f => f.Snooze));
                if (found.FirstOrDefault(f => f.Mail is not null && f.Snooze.BackTo != back.Key).Mail is { } moved)
                    services.ShowNote?.Invoke("Snoozed mail is back in the inbox", $"The folder \"{moved.Subject}\" came from is no longer there.", null);
                woken.AddRange(mail.Select(m => new WokenMail(account.Id, m.MessageId!.Trim(), now)));
            }
        }
        if (done.Count == 0 && woken.Count == 0 && settings.Woken.Count == Snooze.Tidy(settings.Woken, now).Count)
            return;
        // Read the list again: mail snoozed while this ran must stay on it.
        var latest = services.Settings.Snooze;
        services.Settings.Snooze = new SnoozeSettings
        {
            Snoozed = latest.Snoozed.Where(s => !done.Contains(s)).ToList(),
            Woken = [.. Snooze.Tidy(latest.Woken, now), .. woken],
        };
    }


    /// <summary>Runs the rules on new inbox mail in every mailbox. The first look at a mailbox only notes where its inbox is up to.</summary>
    private async Task RunRulesOnArrival(IReadOnlyList<MailAccount> accounts, List<string> failed)
    {
        var settings = services.Settings.MailRules;
        var marks = settings.RanUpTo.ToDictionary();
        var lookedAt = settings.LookedAt.ToDictionary();
        var looked = new Dictionary<string, IReadOnlyList<MailSummary>>();
        var outcomes = new List<RuleOutcome>();
        var money = services.Settings.MoneySort;
        var spotted = new List<(MailAccount Account, MailSummary Mail, MoneySortKind Kind)>();
        IReadOnlyCollection<string>? ownNumbers = null;
        var ownAddresses = accounts.Select(a => a.Address).ToList();
        var clients = services.Clients.List();
        bool IsClient(string address) => ClientMail.For(clients, address) is not null;
        foreach (var account in accounts)
        {
            if (services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Inbox) is not { } inbox)
                continue;
            var (fresh, ranUpTo) = MailRules.Arrived(services.Store.ListMailSummaries(account.Id, inbox.Path, 500),
                settings.RanUpTo.TryGetValue(account.Id, out var mark) ? mark : null,
                settings.LookedAt.TryGetValue(account.Id, out var then) ? then : null);
            if (inbox.Synced is { } read)
                lookedAt[account.Id] = read;
            // Before a rule moves an answer out of the inbox: whoever is waited on has answered, wherever it goes.
            var waiting = services.Settings.Waiting;
            if (Unanswered.Answered(waiting, fresh) is var answered && !ReferenceEquals(answered, waiting))
                services.Settings.Waiting = answered;
            marks[account.Id] = ranUpTo;
            fresh = MailRules.NotRunOn(fresh, settings.RanOn).Fresh;
            looked[account.Id] = fresh;
            var ruled = MailRules.Apply(settings.Rules, fresh);
            outcomes.AddRange(ruled);
            if (!money.On || fresh.Count == 0)
                continue;
            // Money mail the person's own rules didn't already move goes to its kind's folder.
            var moved = ruled.Where(o => o.MoveTo is not null).Select(o => o.Mail.Uid).ToHashSet();
            ownNumbers ??= MoneyMail.OwnNumbers(services.Documents.List());
            foreach (var mail in fresh.Where(m => !moved.Contains(m.Uid)))
                if (MoneyMail.Spot(mail, money, ownNumbers, ownAddresses, IsClient) is { } kind && money.For(kind) is { On: true } sort)
                    spotted.Add((account, mail, sort));
        }
        outcomes.AddRange(await MoneyOutcomes(spotted, failed));
        var possible = Possible(outcomes, failed.Add);
        var done = possible.Count == 0 ? [] : await CarryAsync(possible, e => failed.Add("A mail rule couldn't finish: " + e));
        // A mailbox where the server didn't do all of it is looked at again from the same place at the next check.
        var whole = done.Where(d => d.Whole).Select(d => MailViewKey(d.Did.Mail)).ToHashSet();
        foreach (var again in possible.Where(o => !whole.Contains(MailViewKey(o.Mail))).Select(o => o.Mail.AccountId).Distinct().ToList())
        {
            looked.Remove(again);
            Restore(marks, settings.RanUpTo, again);
            Restore(lookedAt, settings.LookedAt, again);
        }
        services.Settings.ChangeMailRules(now => now with
        {
            // Only what this check moved on: a mailbox removed or added while the server was busy keeps what it has now.
            RanUpTo = MailRules.MarksNow(now.RanUpTo, settings.RanUpTo, marks), LookedAt = MailRules.MarksNow(now.LookedAt, settings.LookedAt, lookedAt), RanOn = MailRules.NotRunOn([.. looked.Values.SelectMany(m => m)], now.RanOn).RanOn,
        });
    }

    private static (string, string, uint) MailViewKey(MailSummary mail) => (mail.AccountId, mail.Folder, mail.Uid);

    private static void Restore<T>(Dictionary<string, T> now, IReadOnlyDictionary<string, T> before, string id)
    {
        if (before.TryGetValue(id, out var was))
            now[id] = was;
        else
            now.Remove(id);
    }

    /// <summary>What can be done of what the rules decided: a move into a folder that is gone is left out and told.</summary>
    public IReadOnlyList<RuleOutcome> Possible(IReadOnlyList<RuleOutcome> outcomes, Action<string> tell)
    {
        var possible = new List<RuleOutcome>();
        foreach (var group in outcomes.GroupBy(o => o.Mail.AccountId))
        {
            var (can, missing) = MailRules.WithoutMissing([.. group], services.Store.ListMailFolders(group.Key).Select(f => f.Path).ToHashSet(StringComparer.Ordinal));
            possible.AddRange(can);
            foreach (var folder in missing)
                tell($"A mail rule moves mail to {folder}, which is no longer there, so it stayed where it was. Change the rule under Mail rules.");
        }
        return possible;
    }


    /// <summary>
    /// What to do with the money mail spotted: its kind's folder (found by name, or made inside Inbox the first time)
    /// and its colour. A folder that can't be made leaves the mail where it is, with its colour.
    /// </summary>
    private async Task<IReadOnlyList<RuleOutcome>> MoneyOutcomes(IReadOnlyList<(MailAccount Account, MailSummary Mail, MoneySortKind Kind)> spotted, List<string> failed)
    {
        var outcomes = new List<RuleOutcome>();
        var paths = new Dictionary<(string, string), string?>();
        foreach (var (account, mail, kind) in spotted)
        {
            var name = kind.Folder.Trim();
            if (name.Length > 0 && !paths.ContainsKey((account.Id, name)))
            {
                string? path = services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Path;
                if (path is null)
                    await Try(async () => path = (await services.Mail.CreateFolderAsync(account, null, name)).Path,
                        e => failed.Add($"{account.Address}: couldn't make the {name} folder for money mail: {e}"));
                paths[(account.Id, name)] = path;
            }
            var to = name.Length > 0 ? paths[(account.Id, name)] : null;
            var outcome = new RuleOutcome(mail, to == mail.Folder ? null : to, kind.Category is { Length: > 0 } c ? [c] : [], false, false);
            if (outcome.DoesAnything)
                outcomes.Add(outcome);
        }
        return outcomes;
    }

    /// <summary>
    /// Does what the rules decided, one mailbox at a time: marks and categories first, then the moves. Returns what was
    /// done, each with the mail where it is now, for <see cref="PutBackAsync"/>: when the server stopped part way, only
    /// what it did, not <see cref="RuleDone.Whole"/>.
    /// </summary>
    public async Task<IReadOnlyList<RuleDone>> CarryAsync(IReadOnlyList<RuleOutcome> outcomes, Action<string> onError)
    {
        var done = new List<RuleDone>();
        var accounts = services.Store.ListMailAccounts();
        foreach (var group in outcomes.GroupBy(o => o.Mail.AccountId))
        {
            if (accounts.FirstOrDefault(a => a.Id == group.Key) is not { } account)
                continue;
            var list = group.ToList();
            var now = list.ToDictionary(o => (o.Mail.Folder, o.Mail.Uid), o => (MailSummary?)o.Mail);
            // What has been done to each so far.
            var did = list.ToDictionary(o => (o.Mail.Folder, o.Mail.Uid), o => new RuleOutcome(o.Mail, null, [], false, false));
            void Did(IEnumerable<MailSummary> mail, Func<RuleOutcome, RuleOutcome> change)
            {
                foreach (var m in mail)
                    did[(m.Folder, m.Uid)] = change(did[(m.Folder, m.Uid)]);
            }
            void Moved(IReadOnlyList<MailSummary> gone, IReadOnlyList<MailMoved> moved, string to)
            {
                Did(gone, d => d with { MoveTo = to });
                foreach (var m in gone)
                    now[(m.Folder, m.Uid)] = null; // not said where it went
                foreach (var m in moved)
                    now[(m.Was.Folder, m.Was.Uid)] = m.Now;
            }
            await Try(async () =>
            {
                if (list.Where(o => o.MarkRead).Select(o => o.Mail).ToList() is { Count: > 0 } read)
                {
                    await services.Mail.MarkAsync(account, read, MailMark.Read, true);
                    Did(read, d => d with { MarkRead = true });
                }
                if (list.Where(o => o.MarkImportant).Select(o => o.Mail).ToList() is { Count: > 0 } important)
                {
                    await services.Mail.MarkAsync(account, important, MailMark.Important, true);
                    Did(important, d => d with { MarkImportant = true });
                }
                foreach (var keyword in list.SelectMany(o => o.Categories).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var into = list.Where(o => o.Categories.Contains(keyword, StringComparer.OrdinalIgnoreCase)).Select(o => o.Mail).ToList();
                    await services.Mail.SetCategoryAsync(account, into, keyword, true);
                    Did(into, d => d with { Categories = [.. d.Categories, keyword] });
                }
                foreach (var move in list.Where(o => o.MoveTo is not null).GroupBy(o => o.MoveTo!))
                {
                    var moving = move.Select(o => o.Mail).ToList();
                    try
                    {
                        Moved(moving, await services.Mail.MoveAsync(account, moving, move.Key), move.Key);
                    }
                    catch (MailPartlyMovedException e)
                    {
                        Moved(e.Gone, e.Moved, move.Key);
                        throw;
                    }
                }
            }, onError);
            foreach (var o in list)
            {
                var done1 = did[(o.Mail.Folder, o.Mail.Uid)];
                var whole = done1.MarkRead == o.MarkRead && done1.MarkImportant == o.MarkImportant && done1.MoveTo == o.MoveTo
                    && o.Categories.All(c => done1.Categories.Contains(c, StringComparer.OrdinalIgnoreCase));
                if (done1.DoesAnything)
                    done.Add(new RuleDone(done1, now[(o.Mail.Folder, o.Mail.Uid)], whole));
            }
        }
        return done;
    }

    /// <summary>Undo for <see cref="CarryAsync"/>: the marks and categories the rules gave come off, and the mail goes back where it was.</summary>
    public async Task PutBackAsync(IReadOnlyList<RuleDone> done, Action<string> onError)
    {
        var accounts = services.Store.ListMailAccounts();
        // Back in the inbox it must not be taken for new mail and moved straight out again.
        services.Settings.ChangeMailRules(rules => rules with { RanOn = MailRules.NotRunOn([.. done.Select(d => d.Did.Mail)], rules.RanOn).RanOn });
        if (done.Count(d => d.Now is null) is > 0 and var lost)
            onError($"the mail server didn't say where it put {lost} of them, so {(lost == 1 ? "it stays" : "they stay")} where the rules moved {(lost == 1 ? "it" : "them")}.");
        foreach (var group in done.Where(d => d.Now is not null).GroupBy(d => d.Did.Mail.AccountId))
        {
            if (accounts.FirstOrDefault(a => a.Id == group.Key) is not { } account)
                continue;
            var list = group.ToList();
            await Try(async () =>
            {
                if (list.Where(d => d.Did.MarkRead).Select(d => d.Now!).ToList() is { Count: > 0 } read)
                    await services.Mail.MarkAsync(account, read, MailMark.Read, false);
                if (list.Where(d => d.Did.MarkImportant).Select(d => d.Now!).ToList() is { Count: > 0 } important)
                    await services.Mail.MarkAsync(account, important, MailMark.Important, false);
                foreach (var keyword in list.SelectMany(d => d.Did.Categories).Distinct(StringComparer.OrdinalIgnoreCase))
                    await services.Mail.SetCategoryAsync(account, list.Where(d => d.Did.Categories.Contains(keyword, StringComparer.OrdinalIgnoreCase)).Select(d => d.Now!).ToList(), keyword, false);
                foreach (var back in list.Where(d => d.Now!.Folder != d.Did.Mail.Folder).GroupBy(d => d.Did.Mail.Folder))
                    await services.Mail.MoveAsync(account, back.Select(d => d.Did.Mail with { Folder = d.Now!.Folder, Uid = d.Now.Uid }).ToList(), back.Key);
            }, onError);
        }
    }
}
