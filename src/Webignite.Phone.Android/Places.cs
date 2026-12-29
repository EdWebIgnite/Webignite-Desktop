using Android.App;
using Android.Content;
using Webignite.Core.Mail;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Android;

/// <summary>Taps from outside Ignis that open a screen of it, and what other apps hand over: something shared, or a mail link.</summary>
internal static class Places
{
    private const string PlaceExtra = "ignis.place";

    /// <summary>Opens Ignis at a place (<see cref="PhonePlaces"/>).</summary>
    public static PendingIntent Opens(Context context, string place)
    {
        var open = new Intent(context, typeof(MainActivity));
        open.PutExtra(PlaceExtra, place);
        // Android tells two apart by this, not by the extras.
        open.SetData(global::Android.Net.Uri.Parse("ignis:" + global::Android.Net.Uri.Encode(place)));
        open.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
        return PendingIntent.GetActivity(context, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    /// <summary>Opens a meeting in its own app or the browser; null when there's no link to one.</summary>
    public static PendingIntent? Joins(Context context, string? link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var join) || join.Scheme is not ("https" or "http"))
            return null;
        var open = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(join.AbsoluteUri));
        open.AddFlags(ActivityFlags.NewTask);
        return PendingIntent.GetActivity(context, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
    }

    /// <summary>Does what an intent from outside asks, once: a place, a share or a mail link. False when it asks nothing.</summary>
    public static bool Take(Context context, Intent? intent)
    {
        if (intent is null)
            return false;
        if (intent.GetStringExtra(PlaceExtra) is { } place)
        {
            intent.RemoveExtra(PlaceExtra);
            PhoneApp.WhenOpen(shell => shell.Open(place));
            return true;
        }
        switch (intent.Action)
        {
            case Intent.ActionSend or Intent.ActionSendMultiple:
                var shared = new Intent(intent);
                // Android hands the same intent over again when it makes the screen anew.
                intent.SetAction(null);
                TakeSharedAsync(context, shared).Forget("Taking in what was shared");
                return true;
            case Intent.ActionSendto or Intent.ActionView when intent.DataString is { } link && link.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase):
                intent.SetAction(null);
                PhoneApp.WhenOpen(shell => shell.WriteFrom(link));
                return true;
            default:
                return false;
        }
    }

    private static async Task TakeSharedAsync(Context context, Intent intent)
    {
        var (files, problem) = await Task.Run(() => Read(context, Links(intent)));
        var shared = new SharedToIgnis(intent.GetStringExtra(Intent.ExtraSubject) ?? intent.GetStringExtra(Intent.ExtraTitle), intent.GetCharSequenceExtra(Intent.ExtraText)?.ToString(), files);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => PhoneApp.WhenOpen(shell =>
        {
            if (files.Count > 0 || !string.IsNullOrWhiteSpace(shared.Text))
                shell.Take(shared);
            if (problem is not null)
                shell.Tell(problem, problem: true);
        }));
    }

    private static List<global::Android.Net.Uri> Links(Intent intent)
    {
#pragma warning disable CA1422, CS0618 // The newer way asks for the kind of thing, which before Android 13 isn't there.
        if (intent.Action == Intent.ActionSendMultiple)
            return [.. (intent.GetParcelableArrayListExtra(Intent.ExtraStream) ?? new List<object>()).OfType<global::Android.Net.Uri>()];
        return intent.GetParcelableExtra(Intent.ExtraStream) is global::Android.Net.Uri one ? [one] : [];
#pragma warning restore CA1422, CS0618
    }

    // Only what another app offers through its own door (content:), never a path: a path could name a file of Ignis's own,
    // which Ignis can read and the app sharing it can't.
    private static (List<PickedFile> Files, string? Problem) Read(Context context, List<global::Android.Net.Uri> links)
    {
        var files = new List<PickedFile>();
        string? problem = null;
        long size = 0;
        foreach (var link in links.Where(l => l.Scheme == ContentResolver.SchemeContent && l.Authority?.StartsWith(context.PackageName!, StringComparison.OrdinalIgnoreCase) != true))
        {
            try
            {
                using var from = context.ContentResolver!.OpenInputStream(link);
                if (from is null)
                    continue;
                using var data = new MemoryStream();
                var part = new byte[81920];
                for (int read; (read = from.Read(part, 0, part.Length)) > 0;)
                {
                    size += read;
                    if (size > OutgoingRules.MaxAttachmentBytes)
                        return (files, "That is too big to email together (18 MB at most), so not all of it came along.");
                    data.Write(part, 0, read);
                }
                files.Add(new PickedFile(NameOf(context, link), data.ToArray()));
            }
            catch (Exception e) when (e is Java.Lang.Exception or IOException)
            {
                PhoneBackground.Note("Reading what was shared", e);
                problem = "The other app didn't let Ignis read all of what was shared.";
            }
        }
        return (files, problem);
    }

    private static string NameOf(Context context, global::Android.Net.Uri link)
    {
        using var rows = context.ContentResolver!.Query(link, [global::Android.Provider.IOpenableColumns.DisplayName], null, null, null);
        var name = rows?.MoveToFirst() == true ? rows.GetString(0) : null;
        return string.IsNullOrWhiteSpace(name) ? "Shared file" : Path.GetFileName(name);
    }
}
