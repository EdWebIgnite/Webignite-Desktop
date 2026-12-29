using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;

namespace Webignite.Phone.Android;

[Activity(Label = "Ignis", Icon = "@drawable/icon", MainLauncher = true, Theme = "@style/Ignis.NoActionBar",
    LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize)]
public sealed class MainActivity : AvaloniaMainActivity
{
    /// <summary>The open screen, for the fingerprint prompt and the scanner, which need one to show over.</summary>
    internal static MainActivity? Showing { get; private set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        Showing = this;
        base.OnCreate(savedInstanceState);
        DrawAsFastAsTheScreen();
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
        Opened(intent);
    }

    // A new mail notification was tapped: open the mail (or inbox) it carries, once.
    private static void Opened(Intent? intent)
    {
        if (intent?.GetStringExtra(MailCheckWorker.AccountExtra) is not { } account
            || intent.GetStringExtra(MailCheckWorker.FolderExtra) is not { } folder)
            return;
        var uid = intent.GetLongExtra(MailCheckWorker.UidExtra, -1);
        intent.RemoveExtra(MailCheckWorker.AccountExtra);
        PhoneApp.Open(new Webignite.Core.Phone.MailTarget(account, folder, uid is >= 0 and <= uint.MaxValue ? (uint)uid : null));
    }

    protected override void OnResume()
    {
        base.OnResume();
        Showing = this;
        HideFromRecents(false);
        PhoneApp.Shell?.CameBack(DateTimeOffset.Now);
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
