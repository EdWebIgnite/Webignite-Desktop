using Android.App;
using Android.Content;
using Android.Runtime;
using AndroidX.Work;
using Webignite.Core.Phone;

namespace Webignite.Phone.Android;

/// <summary>
/// The look for new mail, run by Android's WorkManager about every 15 minutes with a connection, whether Ignis is open
/// or not (<see cref="PhoneMailCheck"/>), and the notifications that say what came (<see cref="MailNotes"/>).
/// </summary>
[Register("za.co.webignite.ignis.MailCheckWorker")]
public sealed class MailCheckWorker(Context context, WorkerParameters parameters) : Worker(context, parameters)
{
    private const string Name = "ignis-new-mail";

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

    /// <summary>Runs the look once more at a time of its own: a snoozed mail comes back then, or one set to go later goes.</summary>
    public static void ScheduleAt(Context app, DateTimeOffset when)
    {
        var wait = Math.Max(0, (long)(when - DateTimeOffset.Now).TotalMilliseconds);
        var constraints = new Constraints.Builder().SetRequiredNetworkType(NetworkType.Connected!).Build();
        var asked = new OneTimeWorkRequest.Builder(Java.Lang.Class.FromType(typeof(MailCheckWorker)));
        asked.SetConstraints(constraints);
        asked.SetInitialDelay(wait, Java.Util.Concurrent.TimeUnit.Milliseconds!);
        var request = (OneTimeWorkRequest)asked.Build();
        WorkManager.GetInstance(app).Enqueue(request);
    }

    public override Result DoWork()
    {
        try
        {
            // What is due first, so a mail back from snooze is among the new mail told about.
            var later = Task.Run(() => InBackground.WithServicesAsync(services => PhoneLater.RunDueAsync(services), [])).GetAwaiter().GetResult();
            MailNotes.Tell(ApplicationContext!, later);
            var found = Task.Run(LookAsync).GetAwaiter().GetResult();
            if (found.Mail.Count > 0)
                MailNotes.Tell(ApplicationContext!, found.Mail, found.Buttons);
            Task.Run(() => ReminderNotes.SayDueAsync(ApplicationContext!)).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Never let a problem out here: it would stop the app. It's written down, and the next look tries again.
            PhoneBackground.Note("Looking for new mail", e);
        }
        return Result.InvokeSuccess()!;
    }

    private static Task<(IReadOnlyList<ArrivedMail> Mail, IReadOnlyList<NoteButton> Buttons)> LookAsync() =>
        InBackground.WithServicesAsync(async services => (await PhoneMailCheck.RunAsync(services), PhoneMailActions.Buttons(services)), ([], []));
}
