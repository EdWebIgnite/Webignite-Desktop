using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Mail;

namespace Webignite.Desktop;

/// <summary>
/// The mail the servers have and this PC doesn't: only the newest of a few folders is kept here. A client's or a
/// person's page shows what is here at once and asks the servers for the rest. Every few hours, and before the morning
/// sweep, they are asked about the mail that looks unanswered and the people who look due, so one answered or mailed in
/// a folder not read here isn't nagged about; what they say is remembered. With no internet, what is on this PC stands.
/// </summary>
public sealed class MailBeyond(AppServices services)
{
    /// <summary>How often the unanswered mail and the people due are asked about while the app is open.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromHours(3);

    // How long a page's answer is used again, and how many pages' answers are held.
    private static readonly TimeSpan Fresh = TimeSpan.FromHours(1);
    private const int MostHeld = 30;

    private readonly Dictionary<string, (DateTimeOffset At, int Most, IReadOnlyList<MailSummary> Found)> held = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> askedAbout = new(StringComparer.Ordinal);
    private DateTimeOffset? nextLook;
    private Task? looking;

    /// <summary>Asks one mailbox's server; the tests put their own here.</summary>
    internal Func<MailAccount, IReadOnlyList<MailAsk>, bool, CancellationToken, Task<IReadOnlyList<IReadOnlyList<MailSummary>>>>? Asking { get; set; }

    /// <summary>Something was found that changes who is waited on or due.</summary>
    public event Action? Changed;

    private Task<IReadOnlyList<IReadOnlyList<MailSummary>>> AskAsync(MailAccount account, IReadOnlyList<MailAsk> asks, bool toShow, CancellationToken cancel) =>
        Asking is { } ask ? ask(account, asks, toShow, cancel) : services.Mail.AskAsync(account, asks, toShow, cancel);

    // Those that can be asked: the demo's are made up, and one with no password can't sign in.
    private IReadOnlyList<MailAccount> Accounts => services.IsDemo ? [] : [.. services.Store.ListMailAccounts().Where(a => Asking is not null || services.Mail.HasPassword(a))];

    /// <summary>Whether there is a server to ask.</summary>
    public bool CanAsk => Accounts.Count > 0;

    /// <summary>
    /// The newest mail with these addresses or domains that isn't on this PC, from every mailbox. Asked for once an hour
    /// at most. Null when no server could be reached, or <paramref name="cancel"/> was given because the page was left.
    /// </summary>
    public async Task<IReadOnlyList<MailSummary>?> WithAsync(IReadOnlyList<string> who, Func<MailSummary, bool> matches, int most, CancellationToken cancel) =>
        who.Count == 0 ? null : await FindAsync(new MailAsk(who, null, false, most), matches, cancel);

    /// <summary>
    /// The same for the mail carrying a mark, such as the mail filed under a project (<see cref="MailProjects.Keyword"/>).
    /// </summary>
    public Task<IReadOnlyList<MailSummary>?> MarkedAsync(string keyword, int most, CancellationToken cancel) =>
        FindAsync(new MailAsk([], null, false, most, keyword), m => MailCategories.Has(m, keyword), cancel);

    /// <summary>Mail was moved, marked or filed: what the servers said of it may not hold any more, so they are asked again.</summary>
    public void Forget() => held.Clear();

    private async Task<IReadOnlyList<MailSummary>?> FindAsync(MailAsk asked, Func<MailSummary, bool> matches, CancellationToken cancel)
    {
        var most = asked.Most;
        var key = asked.Keyword ?? string.Join('|', asked.Who.Select(w => w.ToLowerInvariant()).Order(StringComparer.Ordinal));
        if (held.TryGetValue(key, out var kept) && kept.Most >= most && DateTimeOffset.Now - kept.At < Fresh)
            return [.. kept.Found.Take(most)];
        var accounts = Accounts;
        if (accounts.Count == 0)
            return null;
        var found = new List<MailSummary>();
        var reached = 0;
        foreach (var account in accounts)
        {
            try
            {
                found.AddRange((await AskAsync(account, [asked], true, cancel)).SelectMany(m => m));
                reached++;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (MailException e)
            {
                AppLog.Write("Asking the mail server for mail with someone", e);
            }
        }
        if (reached == 0)
            return null;
        IReadOnlyList<MailSummary> newest = [.. MailSearch.Newest(found.Where(matches)).Take(most)];
        // One mailbox that couldn't be reached is asked again next time.
        if (reached == accounts.Count)
        {
            if (held.Count >= MostHeld)
                held.Remove(held.MinBy(h => h.Value.At).Key);
            held[key] = (DateTimeOffset.Now, most, newest);
        }
        return newest;
    }

    /// <summary>The minute's look: asks a few minutes after the start, then every few hours.</summary>
    public void Tick(DateTimeOffset now)
    {
        nextLook ??= now.AddMinutes(3);
        if (now < nextLook || services.IsDemo)
            return;
        nextLook = now + Every;
        LookAsync(now).Forget("Asking the mail servers who has answered");
    }

    /// <summary>Asks about the mail that looks unanswered and the people who look due. One look at a time, and never for longer than two minutes or so.</summary>
    public Task LookAsync(DateTimeOffset now)
    {
        if (looking is { IsCompleted: false } already)
            return already;
        return looking = CanAsk ? LookNowAsync(now) : Task.CompletedTask;
    }

    private async Task LookNowAsync(DateTimeOffset now)
    {
        using var enough = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var changed = false;
        try
        {
            changed = await AskAnswersAsync(now, enough.Token);
            changed |= await AskTouchAsync(DateOnly.FromDateTime(now.LocalDateTime), enough.Token);
        }
        catch (OperationCanceledException)
        {
            // Long enough: the rest is asked at the next look.
        }
        if (changed)
            Changed?.Invoke();
    }

    // Sent mail that looks unanswered: has anyone it went to written in the conversation, in a folder not read here?
    private async Task<bool> AskAnswersAsync(DateTimeOffset now, CancellationToken cancel)
    {
        var days = Math.Min(services.Settings.MorningSweep.QuietAfterDays, Unanswered.DefaultDays);
        var quiet = (await Task.Run(() => MailWaiting.Find(services, now, days), cancel)).Select(q => q.Mail)
            .Where(m => m.MessageId is { Length: > 0 } id && !(askedAbout.TryGetValue(id, out var at) && now - at < Every)).ToList();
        var own = services.Store.ListMailAccounts().Select(a => a.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var changed = false;
        foreach (var group in quiet.GroupBy(m => m.AccountId))
        {
            if (Accounts.FirstOrDefault(a => a.Id == group.Key) is not { } account)
                continue;
            var mails = group.ToList();
            var asks = mails.Select(m => new MailAsk([.. m.To.Concat(m.Cc).Select(p => p.Address).Where(a => !own.Contains(a)).Distinct(StringComparer.OrdinalIgnoreCase)],
                DateOnly.FromDateTime(m.Date.UtcDateTime), FromOnly: true, Most: 20)).ToList();
            if (await Found(account, asks, cancel) is not { } found)
                continue;
            var before = services.Settings.Waiting;
            var waiting = before;
            for (var i = 0; i < mails.Count; i++)
            {
                askedAbout[mails[i].MessageId!] = now;
                waiting = Unanswered.AnsweredBy(waiting, mails[i], found[i]);
            }
            if (ReferenceEquals(waiting, before))
                continue;
            services.Settings.Waiting = waiting;
            changed = true;
        }
        foreach (var old in askedAbout.Where(a => now - a.Value > Every).Select(a => a.Key).ToList())
            askedAbout.Remove(old);
        return changed;
    }

    // People who look due: when were they last mailed, as far as every mailbox's server knows?
    private async Task<bool> AskTouchAsync(DateOnly today, CancellationToken cancel)
    {
        var people = MailAsks.ToAsk(await Task.Run(() => KeepInTouch.Find(services, today), cancel), services.Settings.TouchSeen, today);
        if (people.Count == 0)
            return false;
        var asks = people.Select(p => new MailAsk([.. p.Emails.Select(e => e.Value)], today.AddDays(-MailAsks.TouchDays), FromOnly: false, Most: 10)).ToList();
        var last = new DateOnly?[people.Count];
        foreach (var account in Accounts)
        {
            // Not known until every mailbox has answered, so they are asked about again at the next look.
            if (await Found(account, asks, cancel) is not { } found)
                return false;
            for (var i = 0; i < people.Count; i++)
                last[i] = MailAsks.Later(last[i], MailAsks.LastOf(people[i], found[i], today));
        }
        var seen = services.Settings.TouchSeen;
        for (var i = 0; i < people.Count; i++)
            seen = MailAsks.With(seen, people[i].Id, last[i], today);
        services.Settings.TouchSeen = seen;
        return last.Any(l => l is not null);
    }

    private async Task<IReadOnlyList<IReadOnlyList<MailSummary>>?> Found(MailAccount account, IReadOnlyList<MailAsk> asks, CancellationToken cancel)
    {
        try
        {
            return await AskAsync(account, asks, false, cancel);
        }
        catch (Exception e) when (e is MailException or OperationCanceledException)
        {
            AppLog.Write("Asking the mail server who has answered", e);
            return null;
        }
    }

    /// <summary>Remembers when someone was last mailed, from what their page found. True when that is later than was known.</summary>
    public bool Remember(Person person, IReadOnlyList<MailSummary> found, DateOnly today)
    {
        var known = services.Settings.TouchSeen;
        if (MailAsks.LastOf(person, found, today) is not { } last || known.FirstOrDefault(s => s.PersonId == person.Id)?.Last >= last)
            return false;
        // The day they were asked about stays as it was: only their newest mail in one place was looked at.
        var asked = known.FirstOrDefault(s => s.PersonId == person.Id)?.Asked ?? today.AddDays(-1);
        services.Settings.TouchSeen = [.. MailAsks.With(known, person.Id, last, today).Select(s => s.PersonId == person.Id ? s with { Asked = asked } : s)];
        return true;
    }
}
