using Android.App;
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
        // Android 13 and newer ask the person once whether Ignis may say when new mail comes.
        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
            RequestPermissions([global::Android.Manifest.Permission.PostNotifications], 1);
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
