using Android.App;
using Android.Content;
using Android.Runtime;
using AndroidX.Work;
using Avalonia.Threading;
using Webignite.Core.Phone;

namespace Webignite.Phone.Android;

/// <summary>
/// The new mail notifications: one a mail, with its first words and the buttons (<see cref="PhoneMailActions"/>),
/// gathered under one line by Android when there are several. Tapping one opens that mail.
/// </summary>
internal static class MailNotes
{
    // What tapping or a button acts on travels in the intent; MainActivity.Opened and MailButton read it back.
    internal const string AccountExtra = "ignis.account";
    internal const string FolderExtra = "ignis.folder";
    internal const string UidExtra = "ignis.uid";
    internal const string ButtonExtra = "ignis.button";
    internal const string WordsExtra = "ignis.words";

    private const string Channel = "new-mail";
    private const string Group = "ignis-new-mail";
    private const int MailNote = 1, AllNote = 2, ProblemNote = 3, LaterNoteId = 4;

    /// <summary>More than this in one go would fill the phone's screen: the rest are only counted.</summary>
    private const int Most = 8;

    public static void Tell(Context context, IReadOnlyList<ArrivedMail> mail, IReadOnlyList<NoteButton> buttons)
    {
        if (Manager(context) is not { } manager)
            return;
        // Oldest first, so the newest ends up on top.
        foreach (var one in mail.Take(Most).Reverse())
            manager.Notify(Tag(one.AccountId, one.Folder, one.Uid), MailNote, One(context, one, buttons));
        var note = PhoneNewMail.Say(mail);
        var style = new Notification.InboxStyle();
        foreach (var line in note.Lines)
            style.AddLine(line);
        manager.Notify(AllNote, Builder(context)
            .SetContentTitle(note.Title)!
            .SetContentText(note.Text)!
            .SetStyle(style)!
            .SetGroup(Group)!
            .SetGroupSummary(true)!
            .SetContentIntent(Opens(context, PhoneNewMail.Opens(mail)))!
            .Build());
    }

    private static Notification One(Context context, ArrivedMail mail, IReadOnlyList<NoteButton> buttons)
    {
        var note = PhoneNewMail.Say([mail]);
        var words = mail.Preview.Trim() is { Length: > 0 } preview ? note.Text + "\n" + preview : note.Text;
        var target = new MailTarget(mail.AccountId, mail.Folder, mail.Uid);
        var builder = Builder(context)
            .SetContentTitle(note.Title)!
            .SetContentText(note.Text)!
            .SetSubText(mail.Mailbox)!
            .SetStyle(new Notification.BigTextStyle().BigText(words))!
            .SetGroup(Group)!
            .SetContentIntent(Opens(context, target))!;
        foreach (var button in buttons)
            builder.AddAction(Action(context, target, button));
        return builder.Build();
    }

    private static Notification.Action Action(Context context, MailTarget target, NoteButton button)
    {
        var intent = Fill(new Intent(context, typeof(MailButton)), target);
        intent.PutExtra(ButtonExtra, (int)button);
        // Android writes the typed reply into the intent, so that one has to be one it can change.
        var flags = PendingIntentFlags.UpdateCurrent
            | (button == NoteButton.Reply && OperatingSystem.IsAndroidVersionAtLeast(31) ? PendingIntentFlags.Mutable
                : button == NoteButton.Reply ? 0 : PendingIntentFlags.Immutable);
        var pressed = PendingIntent.GetBroadcast(context, Number(target) * 8 + (int)button, intent, flags)!;
        var action = new Notification.Action.Builder(null, PhoneMailActions.Label(button), pressed);
        if (button == NoteButton.Reply)
            action.AddRemoteInput(new RemoteInput.Builder(WordsExtra).SetLabel("Your reply")!.Build());
        return action.Build()!;
    }

    internal static PendingIntent Opens(Context context, MailTarget target)
    {
        var open = Fill(new Intent(context, typeof(MainActivity)), target);
        open.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
        return PendingIntent.GetActivity(context, Number(target), open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    private static Intent Fill(Intent intent, MailTarget target)
    {
        intent.PutExtra(AccountExtra, target.AccountId);
        intent.PutExtra(FolderExtra, target.Folder);
        intent.PutExtra(UidExtra, target.Uid is { } uid ? (long)uid : -1L);
        return intent;
    }

    /// <summary>The mail an intent was filled with, once; null when it carries none.</summary>
    public static MailTarget? Take(Intent? intent)
    {
        if (intent?.GetStringExtra(AccountExtra) is not { } account || intent.GetStringExtra(FolderExtra) is not { } folder)
            return null;
        var uid = intent.GetLongExtra(UidExtra, -1);
        intent.RemoveExtra(AccountExtra);
        return new MailTarget(account, folder, uid is >= 0 and <= uint.MaxValue ? (uint)uid : null);
    }

    /// <summary>What came of mail set for later: sent, back from snooze, or why not.</summary>
    public static void Tell(Context context, IReadOnlyList<LaterNote> notes)
    {
        if (notes.Count == 0 || Manager(context) is not { } manager)
            return;
        foreach (var note in notes)
        {
            var builder = Builder(context)
                .SetContentTitle(note.Title)!
                .SetContentText(note.Text)!
                .SetStyle(new Notification.BigTextStyle().BigText(note.Text))!;
            if (note.Opens is { } target)
                builder.SetContentIntent(Opens(context, target));
            manager.Notify(note.Title + note.Text, LaterNoteId, builder.Build());
        }
        if (PhoneApp.Shell is { } shell)
            Dispatcher.UIThread.Post(shell.MailChangedElsewhere);
    }

    /// <summary>The mail was dealt with: its notification goes, and the line over them all with the last one.</summary>
    public static void Done(Context context, MailTarget target)
    {
        if (Manager(context) is not { } manager)
            return;
        manager.Cancel(target.Uid is { } uid ? Tag(target.AccountId, target.Folder, uid) : null, MailNote);
        if (manager.GetActiveNotifications()?.Any(n => n.Id == MailNote && n.Tag != Tag(target.AccountId, target.Folder, target.Uid ?? 0)) != true)
            manager.Cancel(AllNote);
    }

    /// <summary>Ignis was opened, where the mail is: the notifications have done their job. A problem stays until it's read.</summary>
    public static void Clear(Context context)
    {
        if (Manager(context) is not { } manager)
            return;
        foreach (var note in manager.GetActiveNotifications() ?? [])
            if (note.Id is MailNote or AllNote)
                manager.Cancel(note.Tag, note.Id);
    }

    /// <summary>A button couldn't do what was asked, said with why; tapping it opens the mail.</summary>
    public static void Problem(Context context, MailTarget target, NoteButton button, string why)
    {
        var what = button switch
        {
            NoteButton.Reply => "Your reply didn't go",
            NoteButton.Trash => "The mail couldn't be deleted",
            NoteButton.Archive => "The mail couldn't be archived",
            _ => "The mail couldn't be marked read",
        };
        Manager(context)?.Notify(Tag(target.AccountId, target.Folder, target.Uid ?? 0), ProblemNote, Builder(context)
            .SetContentTitle(what)!
            .SetContentText(why)!
            .SetStyle(new Notification.BigTextStyle().BigText(why))!
            .SetContentIntent(Opens(context, target))!
            .Build());
    }

    private static Notification.Builder Builder(Context context) =>
        new Notification.Builder(context, Channel).SetSmallIcon(Resource.Drawable.ic_mail)!.SetAutoCancel(true)!;

    private static NotificationManager? Manager(Context context)
    {
        if (context.GetSystemService(Context.NotificationService) is not NotificationManager manager)
            return null;
        manager.CreateNotificationChannel(new NotificationChannel(Channel, "New mail", NotificationImportance.Default)
        {
            Description = "New mail in your inboxes, looked for about every 15 minutes.",
        });
        return manager;
    }

    private static string Tag(string account, string folder, uint uid) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{account}|{folder}|{uid}");

    // Android tells two intents apart by this number, not by what they carry, so each mail has its own.
    private static int Number(MailTarget target)
    {
        var sum = 17;
        foreach (var letter in Tag(target.AccountId, target.Folder, target.Uid ?? 0))
            sum = unchecked(sum * 31 + letter);
        return (sum & 0x7ffffff);
    }
}

/// <summary>A button on a notification was tapped: the notification goes at once, and the work is handed to Android to run when there's a signal.</summary>
[BroadcastReceiver(Name = "za.co.webignite.ignis.MailButton", Exported = false)]
public sealed class MailButton : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent is null)
            return;
        var words = RemoteInput.GetResultsFromIntent(intent)?.GetCharSequence(MailNotes.WordsExtra);
        var button = intent.GetIntExtra(MailNotes.ButtonExtra, -1);
        if (MailNotes.Take(intent) is not { Uid: { } uid } target || !Enum.IsDefined((NoteButton)button))
            return;
        MailNotes.Done(context, target);
        var data = new AndroidX.Work.Data.Builder()
            .PutString(MailNotes.AccountExtra, target.AccountId)!
            .PutString(MailNotes.FolderExtra, target.Folder)!
            .PutLong(MailNotes.UidExtra, uid)!
            .PutInt(MailNotes.ButtonExtra, button)!
            .PutString(MailNotes.WordsExtra, words)!
            .Build();
        var online = new Constraints.Builder().SetRequiredNetworkType(NetworkType.Connected!).Build();
        var request = (OneTimeWorkRequest)((OneTimeWorkRequest.Builder)new OneTimeWorkRequest.Builder(Java.Lang.Class.FromType(typeof(MailButtonWorker)))
            .SetConstraints(online)
            .SetInputData(data)).Build();
        WorkManager.GetInstance(context).Enqueue(request);
    }
}

/// <summary>Does what a notification's button asked, trying again a few times while the mail server can't be reached.</summary>
[Register("za.co.webignite.ignis.MailButtonWorker")]
public sealed class MailButtonWorker(Context context, WorkerParameters parameters) : Worker(context, parameters)
{
    private const int Tries = 4;

    public override Result DoWork()
    {
        var asked = InputData!;
        var target = new MailTarget(asked.GetString(MailNotes.AccountExtra) ?? "", asked.GetString(MailNotes.FolderExtra) ?? "",
            (uint)asked.GetLong(MailNotes.UidExtra, 0));
        var button = (NoteButton)asked.GetInt(MailNotes.ButtonExtra, (int)NoteButton.Read);
        var words = asked.GetString(MailNotes.WordsExtra);
        try
        {
            var went = Task.Run(() => InBackground.WithServicesAsync(services => PhoneMailActions.RunAsync(services, target, button, words), new NoteOutcome(true)))
                .GetAwaiter().GetResult();
            if (went.TryAgain && RunAttemptCount < Tries)
                return Result.InvokeRetry()!;
            if (!went.Done)
                MailNotes.Problem(ApplicationContext!, target, button, went.Problem ?? "Open Ignis and try again.");
            if (PhoneApp.Shell is { } shell)
                Dispatcher.UIThread.Post(shell.MailChangedElsewhere);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Never let a problem out here: it would stop the app.
            PhoneBackground.Note("A notification's button", e);
            MailNotes.Problem(ApplicationContext!, target, button, "Open Ignis and try again.");
        }
        return Result.InvokeSuccess()!;
    }
}
