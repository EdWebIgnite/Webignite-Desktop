using Android.App;
using Android.OS;
using Android.Widget;

namespace Webignite.Phone.Android;

/// <summary>
/// The home screen's widgets drawn one under the other, as a home screen would, so the android workflow can see that
/// Android takes them. Like <see cref="TryOut"/>, never in an app people get.
/// </summary>
[Activity(Name = "za.co.webignite.ignis.TryOutWidgets", Exported = true)]
public sealed class TryOutWidgets : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var all = new LinearLayout(this) { Orientation = Orientation.Vertical };
        all.SetPadding(24, 160, 24, 24);
        SetContentView(all);
        if (PhoneApp.Shell?.Services is not { } services)
            return;
        foreach (var (views, high) in new[] { (HomeWidgets.Today(this, services), 520), (HomeWidgets.Mail(this, services), 900), (HomeWidgets.Next(this, services), 220), (HomeWidgets.Quick(this), 220) })
            all.AddView(views.Apply(this, all), new LinearLayout.LayoutParams(-1, high) { BottomMargin = 24 });
    }
}
