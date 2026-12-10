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
        Opened(Intent);
        // Android 13 and newer ask the person once whether Ignis may say when new mail comes.
        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
            RequestPermissions([global::Android.Manifest.Permission.PostNotifications], 1);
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
        PhoneApp.Shell?.CameBack(DateTimeOffset.Now);
    }

    protected override void OnPause()
    {
        PhoneApp.Shell?.WentAway(DateTimeOffset.Now);
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        if (Showing == this)
            Showing = null;
        base.OnDestroy();
    }
}

[Application(Label = "Ignis", Icon = "@drawable/icon", AllowBackup = false)]
public sealed class MainApplication(IntPtr handle, JniHandleOwnership ownership) : AvaloniaAndroidApplication<PhoneApp>(handle, ownership)
{
    public override void OnCreate()
    {
        PhoneApp.Phone = new AndroidPhone(this, () => MainActivity.Showing);
        base.OnCreate();
        MailCheckWorker.Schedule(this);
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) => base.CustomizeAppBuilder(builder).WithInterFont();
}
