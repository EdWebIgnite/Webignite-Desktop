using Android.App;
using Android.Content;
using Avalonia.Threading;
using Webignite.Core.Phone;

namespace Webignite.Phone.Android;

/// <summary>Work Android wakes a receiver for, which has a few seconds for it: kept awake until it's done, with a problem written down rather than stopping the app.</summary>
internal static class Woken
{
    public static void Run(BroadcastReceiver receiver, string what, Func<Task> work)
    {
        var waiting = receiver.GoAsync();
        Task.Run(async () =>
        {
            try
            {
                await work();
            }
            catch (Exception e)
            {
                PhoneBackground.Note(what, e);
            }
            finally
            {
                waiting?.Finish();
            }
        }).Forget(what);
    }
}

/// <summary>Reminders (<see cref="PhoneReminders"/>) as Android notifications, with Done on a task and Join on a meeting, and the alarm that wakes Ignis for the next.</summary>
internal static class ReminderNotes
{
    internal const string TaskExtra = "ignis.task", KeyExtra = "ignis.key", NameExtra = "ignis.name";
    private const string Channel = "reminders";
    internal const int Note = 5;

    /// <summary>One alarm, for the next reminder; to the minute, as a calendar's has to be.</summary>
    public static void WakeAt(Context context, DateTimeOffset? when)
    {
        if (context.GetSystemService(Context.AlarmService) is not AlarmManager alarms)
            return;
        var wake = PendingIntent.GetBroadcast(context, 0, new Intent(context, typeof(ReminderAlarm)), PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
        if (when is not { } at)
        {
            alarms.Cancel(wake);
            return;
        }
        if (!OperatingSystem.IsAndroidVersionAtLeast(31) || alarms.CanScheduleExactAlarms())
            alarms.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, at.ToUnixTimeMilliseconds(), wake);
        else
            alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, at.ToUnixTimeMilliseconds(), wake);
    }

    public static async Task SayDueAsync(Context context)
    {
        var due = await InBackground.WithServicesAsync(services =>
        {
            var now = PhoneReminders.Due(services);
            PhoneReminders.Plan(services);
            return Task.FromResult(now);
        }, []);
        if (due.Count > 0 && Manager(context) is { } manager)
            foreach (var reminder in due)
                manager.Notify(reminder.Key, Note, Draw(context, reminder));
        await HomeWidgets.DrawAsync(context);
    }

    private static Notification Draw(Context context, PhoneReminder reminder)
    {
        var builder = new Notification.Builder(context, Channel)
            .SetSmallIcon(Resource.Drawable.ic_bell)!
            .SetAutoCancel(true)!
            .SetContentTitle(reminder.Title)!
            .SetContentText(reminder.Text)!
            .SetStyle(new Notification.BigTextStyle().BigText(reminder.Text))!
            .SetCategory(Notification.CategoryReminder)!
            .SetContentIntent(Places.Opens(context, reminder.Opens))!;
        if (reminder.TaskId is { } task)
        {
            var done = new Intent(context, typeof(ReminderDone));
            done.PutExtra(TaskExtra, task);
            done.PutExtra(KeyExtra, reminder.Key);
            done.PutExtra(NameExtra, reminder.Title);
            done.SetData(global::Android.Net.Uri.Parse("ignis:" + global::Android.Net.Uri.Encode(reminder.Key)));
            builder.AddAction(new Notification.Action.Builder(null, "Done", PendingIntent.GetBroadcast(context, 0, done, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)).Build());
        }
        if (Places.Joins(context, reminder.Join) is { } join)
            builder.AddAction(new Notification.Action.Builder(null, "Join", join).Build());
        return builder.Build();
    }

    internal static NotificationManager? Manager(Context context)
    {
        if (context.GetSystemService(Context.NotificationService) is not NotificationManager manager)
            return null;
        manager.CreateNotificationChannel(new NotificationChannel(Channel, "Reminders", NotificationImportance.High)
        {
            Description = "Appointments and tasks coming up, and what's due in the morning.",
        });
        return manager;
    }
}

/// <summary>The alarm for a reminder; also after the phone starts, Ignis is updated or the clock changes, when Android has forgotten the alarm or it's off.</summary>
[BroadcastReceiver(Name = "za.co.webignite.ignis.ReminderAlarm", Exported = false)]
[IntentFilter([Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced, Intent.ActionTimeChanged, Intent.ActionTimezoneChanged])]
public sealed class ReminderAlarm : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null)
            return;
        // The clock or the time zone changed: .NET's remembered zone is let go before the reminders are planned again.
        if (intent?.Action is Intent.ActionTimeChanged or Intent.ActionTimezoneChanged)
            TimeZoneInfo.ClearCachedData();
        Woken.Run(this, "Reminding", () => ReminderNotes.SayDueAsync(context));
    }
}

/// <summary>Done on a task's reminder: ticked off here at once, and on the PC at its next sync.</summary>
[BroadcastReceiver(Name = "za.co.webignite.ignis.ReminderDone", Exported = false)]
public sealed class ReminderDone : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent?.GetStringExtra(ReminderNotes.TaskExtra) is not { } task)
            return;
        ReminderNotes.Manager(context)?.Cancel(intent.GetStringExtra(ReminderNotes.KeyExtra), ReminderNotes.Note);
        var name = intent.GetStringExtra(ReminderNotes.NameExtra) ?? "Task";
        Woken.Run(this, "Ticking off a task", async () =>
        {
            await InBackground.WithServicesAsync(services =>
            {
                services.Queue.Add(new PhoneChange { Id = PhoneChange.NewId(), At = services.Clock.GetUtcNow(), Kind = PhoneChangeKind.TaskDone, Target = task, Name = name });
                PhoneReminders.Plan(services);
                return Task.FromResult(true);
            }, false);
            // My day, or the task itself, may be on the screen under the reminder.
            if (PhoneApp.Shell is { } shell)
                Dispatcher.UIThread.Post(shell.ChangedOutside);
            // Once its Undo in the app has passed, with a connection.
            MailCheckWorker.ScheduleAt(context, DateTimeOffset.Now + PhoneChanges.UndoFor + TimeSpan.FromSeconds(1));
            await HomeWidgets.DrawAsync(context);
        });
    }
}
