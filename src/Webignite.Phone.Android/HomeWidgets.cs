using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Views;
using Android.Widget;

namespace Webignite.Phone.Android;

/// <summary>
/// Ignis's widgets on the home screen: today, unread mail, what's next, and a row of buttons. What they say comes from
/// <see cref="PhoneWidgets"/>; here it is only drawn, in Android's own way. They're drawn again every half hour, after
/// each look for mail, with each reminder, and whenever Ignis goes out of sight.
/// </summary>
internal static class HomeWidgets
{
    private static readonly (Type Provider, Func<Context, PhoneServices, RemoteViews> Draw)[] All =
    [
        (typeof(TodayWidget), Today), (typeof(MailWidget), Mail), (typeof(NextWidget), Next), (typeof(QuickWidget), (context, _) => Quick(context)),
    ];

    private static readonly SemaphoreSlim Drawing = new(1, 1);

    /// <summary>Draws the ones the person put on the home screen; does nothing when there are none.</summary>
    public static async Task DrawAsync(Context context)
    {
        if (AppWidgetManager.GetInstance(context) is not { } manager)
            return;
        var there = All.Select(w => (w.Draw, Ids: manager.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(w.Provider))) ?? [])).Where(w => w.Ids.Length > 0).ToList();
        if (there.Count == 0)
            return;
        await Drawing.WaitAsync();
        try
        {
            await InBackground.WithServicesAsync(services =>
            {
                foreach (var (draw, ids) in there)
                    manager.UpdateAppWidget(ids, draw(context, services));
                return Task.FromResult(true);
            }, false);
        }
        finally
        {
            Drawing.Release();
        }
    }

    private static RemoteViews Views(Context context, int layout) => new(context.PackageName, layout);

    public static RemoteViews Today(Context context, PhoneServices services)
    {
        var views = Views(context, Resource.Layout.widget_today);
        Fill(context, views, PhoneWidgets.Today(services), Resource.Layout.widget_line);
        views.SetOnClickPendingIntent(Resource.Id.widget_whole, Places.Opens(context, PhonePlaces.MyDay));
        views.SetOnClickPendingIntent(Resource.Id.widget_add, Places.Opens(context, PhonePlaces.NewTask));
        return views;
    }

    public static RemoteViews Mail(Context context, PhoneServices services)
    {
        var views = Views(context, Resource.Layout.widget_mail);
        Fill(context, views, PhoneWidgets.Mail(services), Resource.Layout.widget_mail_line);
        views.SetOnClickPendingIntent(Resource.Id.widget_whole, Places.Opens(context, PhonePlaces.Inbox));
        views.SetOnClickPendingIntent(Resource.Id.widget_add, Places.Opens(context, PhonePlaces.Write));
        return views;
    }

    public static RemoteViews Next(Context context, PhoneServices services)
    {
        var next = PhoneWidgets.Next(services);
        var views = Views(context, Resource.Layout.widget_next);
        views.SetTextViewText(Resource.Id.next_when, next.When);
        views.SetTextViewText(Resource.Id.next_what, next.What);
        views.SetOnClickPendingIntent(Resource.Id.widget_whole, Places.Opens(context, next.Opens));
        var join = Places.Joins(context, next.Join);
        views.SetViewVisibility(Resource.Id.next_join, join is null ? ViewStates.Gone : ViewStates.Visible);
        if (join is not null)
            views.SetOnClickPendingIntent(Resource.Id.next_join, join);
        return views;
    }

    public static RemoteViews Quick(Context context)
    {
        var views = Views(context, Resource.Layout.widget_quick);
        views.SetOnClickPendingIntent(Resource.Id.quick_mail, Places.Opens(context, PhonePlaces.Write));
        views.SetOnClickPendingIntent(Resource.Id.quick_task, Places.Opens(context, PhonePlaces.NewTask));
        views.SetOnClickPendingIntent(Resource.Id.quick_entry, Places.Opens(context, PhonePlaces.NewEntry));
        views.SetOnClickPendingIntent(Resource.Id.quick_quote, Places.Opens(context, PhonePlaces.NewQuote));
        return views;
    }

    private static void Fill(Context context, RemoteViews views, WidgetShown shown, int line)
    {
        views.SetTextViewText(Resource.Id.widget_heading, shown.Heading);
        views.RemoveAllViews(Resource.Id.widget_lines);
        foreach (var one in shown.Lines)
        {
            var row = Views(context, line);
            row.SetTextViewText(Resource.Id.line_lead, one.Lead);
            row.SetTextViewText(Resource.Id.line_text, one.Text);
            if (one.IsLate)
                row.SetTextColor(Resource.Id.line_lead, new global::Android.Graphics.Color(context.GetColor(Resource.Color.ignis_attention)));
            row.SetOnClickPendingIntent(Resource.Id.line_whole, one.Mail is { } mail ? MailNotes.Opens(context, mail) : Places.Opens(context, one.Opens));
            views.AddView(Resource.Id.widget_lines, row);
        }
        var under = shown.More.Length > 0 ? shown.More : shown.Empty;
        views.SetTextViewText(Resource.Id.widget_more, under);
        views.SetViewVisibility(Resource.Id.widget_more, under.Length > 0 ? ViewStates.Visible : ViewStates.Gone);
    }
}

/// <summary>Android asks for a widget to be drawn: when it is put on the home screen, after the phone starts, and every half hour.</summary>
public abstract class IgnisWidget : AppWidgetProvider
{
    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds)
    {
        if (context is not null)
            Woken.Run(this, "Drawing the widgets", () => HomeWidgets.DrawAsync(context));
    }
}

[BroadcastReceiver(Name = "za.co.webignite.ignis.TodayWidget", Label = "Today", Exported = false)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_today_info")]
public sealed class TodayWidget : IgnisWidget;

[BroadcastReceiver(Name = "za.co.webignite.ignis.MailWidget", Label = "Unread mail", Exported = false)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_mail_info")]
public sealed class MailWidget : IgnisWidget;

[BroadcastReceiver(Name = "za.co.webignite.ignis.NextWidget", Label = "Next appointment", Exported = false)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_next_info")]
public sealed class NextWidget : IgnisWidget;

[BroadcastReceiver(Name = "za.co.webignite.ignis.QuickWidget", Label = "Quick buttons", Exported = false)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_quick_info")]
public sealed class QuickWidget : IgnisWidget;
