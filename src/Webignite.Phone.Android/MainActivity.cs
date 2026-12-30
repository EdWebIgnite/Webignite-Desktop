using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Avalonia;
using Avalonia.Android;
using Webignite.Phone.Controls;

namespace Webignite.Phone.Android;

[Activity(Name = "za.co.webignite.ignis.Main", Label = "Ignis", Icon = "@drawable/icon", MainLauncher = true, Exported = true, Theme = "@style/Ignis.NoActionBar",
    LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize)]
[MetaData("android.app.shortcuts", Resource = "@xml/shortcuts")]
// Ignis in Android's list when something is shared, and for mail links.
[IntentFilter([Intent.ActionSend, Intent.ActionSendMultiple], Categories = [Intent.CategoryDefault], DataMimeType = "*/*")]
[IntentFilter([Intent.ActionSendto], Categories = [Intent.CategoryDefault], DataScheme = "mailto")]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = "mailto")]
public sealed class MainActivity : AvaloniaMainActivity
{
    /// <summary>The open screen, for the fingerprint prompt and the scanner, which need one to show over.</summary>
    internal static MainActivity? Showing { get; private set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        Showing = this;
        base.OnCreate(savedInstanceState);
        DrawAsFastAsTheScreen();
        Motion.Buzz = () => Window?.DecorView.PerformHapticFeedback(FeedbackConstants.ClockTick);
        Opened(Intent);
        // Once the first screen is up and nothing is moving, the viewer mail opens in is made ready.
        new Handler(Looper.MainLooper!).PostDelayed(() => Looper.MyQueue().AddIdleHandler(new WhenIdle(() =>
        {
            if (Showing == this && !IsFinishing)
                AndroidMailViewer.Ready(this);
        })), 1500);
        // Android 13 and newer ask the person once whether Ignis may say when new mail comes.
        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
            RequestPermissions([global::Android.Manifest.Permission.PostNotifications], 1);
    }

    // Many phones can draw 90 or 120 times a second, but only do for an app that asks. Same size, just the quickest.
    private void DrawAsFastAsTheScreen()
    {
        var display = OperatingSystem.IsAndroidVersionAtLeast(30) ? Display : WindowManager?.DefaultDisplay;
        if (Window is not { Attributes: { } looks } window || display?.GetMode() is not { } now)
            return;
        var best = (display.GetSupportedModes() ?? [])
            .Where(m => m.PhysicalWidth == now.PhysicalWidth && m.PhysicalHeight == now.PhysicalHeight)
            .MaxBy(m => m.RefreshRate);
        if (best is null || best.ModeId == now.ModeId)
            return;
        looks.PreferredDisplayModeId = best.ModeId;
        window.Attributes = looks;
    }

    // Out of sight and the phone is short of memory: what can be made again is let go of.
    public override void OnTrimMemory(TrimMemory level)
    {
        base.OnTrimMemory(level);
        if (level < TrimMemory.Background)
            return;
        AndroidMailViewer.LetGo();
        PhoneApp.Shell?.LetGoOfUnused();
    }

    // Already open, a tapped notification arrives here instead.
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        // What making the screen anew reads: this one, already done with, not the one Ignis was first opened by.
        Intent = intent;
        Opened(intent);
    }

    // A new mail notification was tapped, or anything else outside opened Ignis: done once.
    private void Opened(Intent? intent)
    {
        // Opened again from the recent apps list after Android closed it, Ignis is handed the intent it was first opened
        // by: that share, mail link or notification was dealt with then.
        if (intent is not null && intent.Flags.HasFlag(ActivityFlags.LaunchedFromHistory))
            return;
        if (MailNotes.Take(intent) is { } target)
            PhoneApp.Open(target);
        else
            Places.Take(this, intent);
    }

    private ViewModels.PhoneShell? watched;

    // Android shows a picture of the last screen in its list of recent apps, also after the money has locked again. A
    // screen with amounts on it is left out of that picture (Android 13 and newer; screenshots still work).
    private void KeepMoneyOutOfRecents()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33) || PhoneApp.Shell is not { } shell)
            return;
        if (watched != shell)
        {
            watched = shell;
            shell.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(shell.ShowsMoney) or nameof(shell.IsLocked) && Showing is { IsFinishing: false } screen && OperatingSystem.IsAndroidVersionAtLeast(33))
                    screen.SetRecentsScreenshotEnabled(!shell.ShowsMoney);
            };
        }
        SetRecentsScreenshotEnabled(!shell.ShowsMoney);
    }

    private const int Asking = 7301;
    private TaskCompletionSource<bool>? asking;

    /// <summary>Opens another app for an answer, such as the camera; true when the person finished there rather than backing out.</summary>
    internal Task<bool> AskAsync(Intent intent)
    {
        asking?.TrySetResult(false);
        asking = new TaskCompletionSource<bool>();
        try
        {
            StartActivityForResult(intent, Asking);
        }
        catch (ActivityNotFoundException)
        {
            asking.TrySetResult(false);
        }
        return asking.Task;
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == Asking)
            asking?.TrySetResult(resultCode == Result.Ok);
    }

    protected override void OnResume()
    {
        base.OnResume();
        // .NET remembers the time zone for as long as the app lives; after a flight, times would stay in the old one.
        TimeZoneInfo.ClearCachedData();
        Showing = this;
        HideFromRecents(false);
        // "Remove animations" in the phone's accessibility settings sets this to nought.
        Motion.On = global::Android.Provider.Settings.Global.GetFloat(ContentResolver, global::Android.Provider.Settings.Global.AnimatorDurationScale, 1) > 0;
        PhoneApp.Shell?.CameBack(DateTimeOffset.Now);
        KeepMoneyOutOfRecents();
        MailNotes.Clear(this);
#if TRYOUT
        TryOut.Follow(PhoneApp.Shell);
#endif
    }

    protected override void OnPause()
    {
        PhoneApp.Shell?.WentAway(DateTimeOffset.Now);
        HideFromRecents(true);
        base.OnPause();
    }

    // On a phone with a lock, the picture of Ignis among the recent apps doesn't show what was open. Android 13 has a
    // switch for just that; before it, the screen is marked private while Ignis is out of sight, so screenshots of it
    // open still work.
    private void HideFromRecents(bool away)
    {
        var hide = PhoneApp.Phone?.CanLock == true;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            SetRecentsScreenshotEnabled(!hide);
        else if (hide && away)
            Window?.AddFlags(global::Android.Views.WindowManagerFlags.Secure);
        else
            Window?.ClearFlags(global::Android.Views.WindowManagerFlags.Secure);
    }

    protected override void OnDestroy()
    {
        if (Showing == this)
            Showing = null;
        AndroidMailViewer.LetGo();
        base.OnDestroy();
    }
}

/// <summary>Something for when the screen has nothing else to do, once.</summary>
internal sealed class WhenIdle(Action act) : Java.Lang.Object, MessageQueue.IIdleHandler
{
    public bool QueueIdle()
    {
        act();
        return false;
    }
}

[Application(Label = "Ignis", Icon = "@drawable/icon", AllowBackup = false)]
public sealed class MainApplication(IntPtr handle, JniHandleOwnership ownership) : AvaloniaAndroidApplication<PhoneApp>(handle, ownership)
{
    public override void OnCreate()
    {
        var phone = new AndroidPhone(this, () => MainActivity.Showing);
#if TRYOUT
        TryOut.Fill(phone);
#endif
        PhoneApp.Phone = phone;
        base.OnCreate();
        // Off to the side, so the first screen doesn't wait for it.
        Task.Run(() => MailCheckWorker.Schedule(this)).Forget("Asking Android to look for new mail");
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) => base.CustomizeAppBuilder(builder).WithInterFont();
}
