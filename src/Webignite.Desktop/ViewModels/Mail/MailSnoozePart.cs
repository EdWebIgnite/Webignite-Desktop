using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Snooze: the picked mail moves to a hidden Snoozed folder on the server until its time, then comes back to the
/// folder it came from, unread and at the top of the list. The rules for when are in Core.Mail.Snooze.
/// </summary>
public sealed partial class MailSnoozePart(AppServices services, MailViewModel page) : ViewModelBase
{
    /// <summary>The quick snooze times, then "Pick a date", for the toolbar button and the right-click menu.</summary>
    public IReadOnlyList<MailMenuItem> SnoozeMenu()
    {
        var mail = page.Targets();
        var items = Snooze.Choices(DateTimeOffset.Now, TimeZoneInfo.Local)
            .Select(c => new MailMenuItem(c.Label, () => SnoozeUntil(c.When, mail)) { IsEnabled = mail.Count > 0 })
            .ToList();
        if (page.InBox)
            return items; // a day is picked on the Mail page
        items.Add(MailMenuItem.Separator);
        items.Add(new("Pick a date…", () =>
        {
            StartPickSnooze();
            return Task.CompletedTask;
        }) { IsEnabled = mail.Count > 0 });
        return items;
    }

    [ObservableProperty] public partial bool PickingSnooze { get; set; }
    [ObservableProperty] public partial DateTime? SnoozeDay { get; set; }
    [ObservableProperty] public partial int SnoozeHour { get; set; } = 8;

    public static IReadOnlyList<int> SnoozeHours { get; } = Enumerable.Range(6, 16).ToList();

    private IReadOnlyList<MailSummary> snoozePicking = [];

    private void StartPickSnooze()
    {
        snoozePicking = page.Targets();
        SnoozeDay = DateTime.Today.AddDays(2);
        SnoozeHour = 8;
        PickingSnooze = true;
    }

    [RelayCommand]
    private async Task ConfirmSnoozePick()
    {
        if (SnoozeDay is not { } day)
            return;
        if (Snooze.At(DateOnly.FromDateTime(day), SnoozeHour, DateTimeOffset.Now, TimeZoneInfo.Local) is not { } when)
        {
            page.SetStatus("That time has already passed. Pick a later one.", true);
            return;
        }
        PickingSnooze = false;
        await SnoozeUntil(when, snoozePicking);
    }

    [RelayCommand]
    private void CancelSnoozePick() => PickingSnooze = false;

    /// <summary>Moves the mail to the Snoozed folder of its mailbox, making the folder the first time. True when all of it is snoozed.</summary>
    internal async Task<bool> SnoozeUntil(DateTimeOffset until, IReadOnlyList<MailSummary> mail)
    {
        var withId = mail.Where(m => !string.IsNullOrWhiteSpace(m.MessageId)).ToList();
        var skipped = mail.Count - withId.Count;
        var snoozed = new List<SnoozedMail>();
        var moved = new List<MailSummary>();
        var whereTo = new List<MailMoved>();
        string? partly = null;
        foreach (var (account, all) in page.ByMailbox(withId))
        {
            // Mail already in Snoozed stays there and only gets another time.
            var folders = services.Store.ListMailFolders(account.Id);
            var there = folders.FirstOrDefault(Snooze.IsSnoozeFolder)?.Path;
            var list = all.Where(m => m.Folder != there).ToList();
            var ok = list.Count == 0 || await page.Run(async () =>
            {
                var folder = services.Store.ListMailFolders(account.Id).FirstOrDefault(Snooze.IsSnoozeFolder)
                    ?? (services.IsDemo ? new MailFolder { AccountId = account.Id, Path = Snooze.FolderName, Name = Snooze.FolderName }
                        : await services.Mail.CreateFolderAsync(account, null, Snooze.FolderName));
                try
                {
                    whereTo.AddRange(await page.MoveMailAsync(account, list, folder.Path));
                }
                catch (MailPartlyMovedException e)
                {
                    (list, partly) = ([.. e.Gone], e.Message);
                    whereTo.AddRange(e.Moved);
                }
            }, quiet: true);
            if (!ok)
                continue;
            moved.AddRange(list);
            var known = services.Settings.Snooze.Snoozed;
            snoozed.AddRange(list.Concat(all.Where(m => m.Folder == there)).Select(m => new SnoozedMail
            {
                AccountId = account.Id, MessageId = m.MessageId!.Trim(), BackTo = Snooze.ComesFrom(m, known, folders), Until = until, Subject = m.Subject,
            }));
        }
        if (snoozed.Count > 0)
        {
            var settings = services.Settings.Snooze;
            services.Settings.Snooze = settings with { Snoozed = Snooze.With(settings.Snoozed, snoozed) };
            // Taken back, the mail goes where it was, or keeps the time it had.
            var before = settings.Snoozed.Where(s => snoozed.Any(n => n.AccountId == s.AccountId && n.MessageId == s.MessageId)).ToList();
            services.OfferUndo($"Snoozed {MailViewModel.Count(snoozed.Count)}", () =>
            {
                var now = services.Settings.Snooze;
                services.Settings.Snooze = now with { Snoozed = [.. now.Snoozed.Where(s => !snoozed.Contains(s)), .. before] };
                page.PutBack(whereTo).Forget("Bringing snoozed mail back", tell: true);
            });
            page.RemovedAndReload(moved);
            page.SetStatus($"Snoozed {MailViewModel.Count(snoozed.Count)} {Snooze.Until(until, DateTimeOffset.Now)}. Ignis on this PC brings {(snoozed.Count == 1 ? "it" : "them")} back."
                + (partly is null ? "" : " " + partly) + (skipped > 0 ? $" {MailViewModel.Count(skipped)} couldn't be snoozed, as the mail server gave no ID to find it again by." : ""), partly is not null);
        }
        else if (skipped > 0)
            page.SetStatus("This mail can't be snoozed: the mail server gave no ID to find it again by.", true);
        return snoozed.Count == mail.Count;
    }

    /// <summary>When a mail counts as arriving for the list's order: mail back from snooze counts from when it came back.</summary>
    internal Func<MailSummary, DateTimeOffset> Arrival()
    {
        var woken = services.Settings.Snooze.Woken;
        var now = DateTimeOffset.Now;
        return woken.Count == 0 ? m => m.Date : m => Snooze.Arrived(m, woken, now);
    }
}
