using Webignite.Core.Phone;

namespace Webignite.Phone.ViewModels;

// Tasks and calendar entries changed on the phone: shown changed at once, with Undo for a few seconds, then on their way
// to my PC, which does them. The phone looks for its answer a few times after that while it's open.
public sealed partial class PhoneShell
{
    /// <summary>How long after a change went the phone looks for the PC's answer; after the last, the usual syncs do.</summary>
    private static readonly TimeSpan[] LooksAgain = [TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(45), TimeSpan.FromMinutes(2)];

    private CancellationTokenSource? sending;

    /// <summary>The sending under way; the tests wait for it.</summary>
    internal Task Sending { get; private set; } = Task.CompletedTask;

    internal void Change(PhoneChange change, string said)
    {
        Services.Queue.Add(change);
        PlanSoon();
        ShowChanges();
        Tell(said, actionText: "Undo", action: () => TakeBackAsync(change), lasts: PhoneChanges.UndoFor);
        SendSoon();
    }

    /// <summary>The planning under way; the tests wait for it.</summary>
    internal Task Planning { get; private set; } = Task.CompletedTask;

    // Away from the screen: finding the next reminder opens the whole calendar and task list.
    private void PlanSoon()
    {
        Planning = Task.Run(() => PhoneReminders.Plan(Services));
        Planning.Forget("Planning the next reminder");
    }

    private Task TakeBackAsync(PhoneChange change)
    {
        if (Services.Queue.Ready().Any(c => c.Id == change.Id) || !Services.Queue.TakeBack(change.Id))
            Tell("It's on its way to your PC already. Change it back there, or here once it's through.", problem: true);
        else
        {
            Note = null;
            PlanSoon();
            ShowChanges();
        }
        return Task.CompletedTask;
    }

    /// <summary>A quote or invoice was made, changed or sent here: shown so, and on its way to every PC.</summary>
    internal void DocumentsChanged()
    {
        ShowChanges();
        SendSoon();
    }

    /// <summary>Something was changed outside the screens, such as Done tapped on a reminder: what is showing shows it.</summary>
    public void ChangedOutside() => ShowChanges();

    private void ShowChanges()
    {
        if (Current is BusinessPage page)
            page.ShowAgain();
        else if (Current is TaskViewModel or EventViewModel or DocumentViewModel)
            Current.ShownAsync().Forget("Opening " + Current.Title);
    }

    private void SendSoon()
    {
        sending?.Cancel();
        sending?.Dispose();
        sending = new CancellationTokenSource();
        Sending = SendChangesAsync(sending.Token);
        Sending.Forget("Sending a change to the PC");
    }

    private async Task SendChangesAsync(CancellationToken cancel)
    {
        try
        {
            // A little over, so the last one's Undo has passed for certain.
            await Wait(PhoneChanges.UndoFor + TimeSpan.FromMilliseconds(300), cancel);
            await SyncAfreshAsync();
            foreach (var later in LooksAgain)
            {
                if (Services.Queue.Waiting().Count == 0)
                    return;
                await Wait(later, cancel);
                await SyncAfreshAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // Another change was made meanwhile, whose sending takes this one along, or the app went out of sight.
        }
    }

    private async Task SyncAfreshAsync()
    {
        // One already running may have looked for changes before this one was made.
        await Services.SettleAsync();
        await Services.SyncBusinessAsync();
        ShowChanges();
        SayNotDone();
    }

    /// <summary>
    /// Says what my PC couldn't do, and goes on saying it after each sync until OK is tapped: an invoice that wasn't
    /// emailed after all must not pass in a note that another note took the place of.
    /// </summary>
    internal void SayNotDone()
    {
        // One at a time: a mail that didn't go is read first, and its OK brings this.
        if (Services.NotDone is not { Count: > 0 } not || SaysNotSent)
            return;
        Tell(not.Count == 1 ? $"Your PC couldn't change \"{not[0].Name}\". {not[0].Problem}"
            : $"Your PC couldn't do {not.Count} of your changes. The last was \"{not[^1].Name}\": {not[^1].Problem}", problem: true, actionText: "OK", action: () =>
            {
                Services.ToldNotDone();
                Note = null;
                SayNotSent();
                return Task.CompletedTask;
            }, lasts: TimeSpan.FromMinutes(10));
    }

    /// <summary>Sends everything changed here now, Undo or not; false when some of it couldn't go.</summary>
    internal async Task<bool> SendAllAsync()
    {
        if (Services.Queue.Waiting().Count == 0 && Services.Sync.DocumentsToSend.Count == 0)
            return true;
        sending?.Cancel();
        Note = null;
        Services.SendsAll = true;
        try
        {
            await Services.SettleAsync();
            return await Services.SyncBusinessAsync() is { Problem: null, Skipped: false };
        }
        finally
        {
            Services.SendsAll = false;
        }
    }

    // Put away: nobody is there to undo, so everything goes now, while Android still lets it.
    private void SendBeforeLeaving()
    {
        sending?.Cancel();
        if (Services.Queue.Waiting().Count == 0 && Services.Sync.DocumentsToSend.Count == 0)
            return;
        Services.SendsAll = true;
        Note = null;
        Sending = SyncAfreshAsync();
        Sending.Forget("Sending a change to the PC");
    }

    private void BackToChanges()
    {
        Services.SendsAll = false;
        if (Services.Queue.Waiting().Count > 0 || Services.Sync.DocumentsToSend.Count > 0)
            SendSoon();
        SayNotDone();
    }
}
