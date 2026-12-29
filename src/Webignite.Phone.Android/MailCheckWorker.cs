using Android.App;
using Android.Content;
using Android.Runtime;
using AndroidX.Work;
using Webignite.Core.Phone;

namespace Webignite.Phone.Android;

/// <summary>
/// The look for new mail, run by Android's WorkManager about every 15 minutes with a connection, whether Ignis is open
/// or not (<see cref="PhoneMailCheck"/>), and the notification that says what came. Tapping it opens Ignis.
/// </summary>
[Register("za.co.webignite.ignis.MailCheckWorker")]
public sealed class MailCheckWorker(Context context, WorkerParameters parameters) : Worker(context, parameters)
{
    private const string Name = "ignis-new-mail";
    private const string Channel = "new-mail";
    private const int NoteId = 1;

    /// <summary>Asks Android to run the look every 15 minutes while there's a connection; once asked, it stays asked.</summary>
    public static void Schedule(Context app)
    {
        var constraints = new Constraints.Builder().SetRequiredNetworkType(NetworkType.Connected!).Build();
        var request = new PeriodicWorkRequest.Builder(Java.Lang.Class.FromType(typeof(MailCheckWorker)),
                (long)PhoneNewMail.Every.TotalMinutes, Java.Util.Concurrent.TimeUnit.Minutes!)
            .SetConstraints(constraints)
            .Build();
        WorkManager.GetInstance(app).EnqueueUniquePeriodicWork(Name, ExistingPeriodicWorkPolicy.Keep!, (PeriodicWorkRequest)request);
    }

    public override Result DoWork()
    {
        try
        {
            var found = Task.Run(LookAsync).GetAwaiter().GetResult();
            if (found.Count > 0)
                Tell(ApplicationContext!, PhoneNewMail.Say(found), PhoneNewMail.Opens(found));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Never let a problem out here: it would stop the app. It's written down, and the next look tries again.
            PhoneBackground.Note("Looking for new mail", e);
        }
        return Result.InvokeSuccess()!;
    }

    // The open app's services when Ignis is running; otherwise its own, let go of afterwards.
    private async Task<IReadOnlyList<ArrivedMail>> LookAsync()
    {
        if (PhoneApp.Shell?.Services is { } open)
            return PhoneMailCheck.ToShow(open, await PhoneMailCheck.RunAsync(open), StillUp());
        var phone = PhoneApp.Phone ?? new AndroidPhone(ApplicationContext!, () => null);
        if (!File.Exists(Path.Combine(phone.DataFolder, "ignis-phone.db")))
            return [];
        await using var services = new PhoneServices(phone);
        return PhoneMailCheck.ToShow(services, await PhoneMailCheck.RunAsync(services), StillUp());
    }

    // Whether the last notification is still there: not tapped and not swiped away.
    private bool StillUp() => ApplicationContext!.GetSystemService(Context.NotificationService) is NotificationManager manager
        && manager.GetActiveNotifications()?.Any(n => n.Id == NoteId) == true;

    // What tapping it opens travels in the intent; MainActivity reads it back (MainActivity.Opened).
    internal const string AccountExtra = "ignis.account";
    internal const string FolderExtra = "ignis.folder";
    internal const string UidExtra = "ignis.uid";

    private static void Tell(Context context, NewMailNote note, MailTarget target)
    {
        if (context.GetSystemService(Context.NotificationService) is not NotificationManager manager)
            return;
        manager.CreateNotificationChannel(new NotificationChannel(Channel, "New mail", NotificationImportance.Default)
        {
            Description = "New mail in your inboxes, looked for about every 15 minutes.",
        });
        var open = new Intent(context, typeof(MainActivity));
        open.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
        open.PutExtra(AccountExtra, target.AccountId);
        open.PutExtra(FolderExtra, target.Folder);
        open.PutExtra(UidExtra, target.Uid is { } uid ? (long)uid : -1L);
        var tap = PendingIntent.GetActivity(context, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var builder = new Notification.Builder(context, Channel)
            .SetSmallIcon(Resource.Drawable.ic_mail)!
            .SetContentTitle(note.Title)!
            .SetContentText(note.Text)!
            .SetContentIntent(tap)!
            .SetAutoCancel(true)!;
        if (note.Lines.Count > 0)
        {
            var style = new Notification.InboxStyle();
            foreach (var line in note.Lines)
                style.AddLine(line);
            builder.SetStyle(style);
        }
        manager.Notify(NoteId, builder.Build());
    }
}
