using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Webignite.Core.Phone;
using Webignite.Phone.Controls;
using Webignite.Phone.ViewModels;
using Webignite.Phone.Views;

namespace Webignite.Phone;

/// <summary>Ignis on the phone. The Android app sets <see cref="Phone"/> before Avalonia starts it.</summary>
public sealed class PhoneApp : Application
{
    /// <summary>What the phone gives the app: set once, before the app starts.</summary>
    public static IPhone? Phone { get; set; }

    /// <summary>The open app's frame, for the Android app to tell it about the back button and going out of sight.</summary>
    public static PhoneShell? Shell { get; private set; }

    private static Action<PhoneShell>? opening;

    /// <summary>
    /// A new mail notification was tapped: opens what it points at, now if the app is running, else once it has started.
    /// </summary>
    public static void Open(MailTarget target) => WhenOpen(shell => shell.Open(target));

    /// <summary>
    /// A reminder, a widget or something shared opened Ignis: done now if the app is running, else once it has started.
    /// </summary>
    public static void WhenOpen(Action<PhoneShell> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        if (Shell is { } shell)
            open(shell);
        else
            opening = open;
    }

    /// <summary>The app's screen, for the Android app's file pickers, which open over it.</summary>
    public static Control? View { get; private set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IActivityApplicationLifetime activity)
            activity.MainViewFactory = MainView;
        else if (ApplicationLifetime is ISingleViewApplicationLifetime single)
            single.MainView = MainView();
        base.OnFrameworkInitializationCompleted();
    }

    private static ShellView MainView()
    {
        if (Shell is null)
        {
            var phone = Phone ?? throw new InvalidOperationException("The Android app sets PhoneApp.Phone before it starts.");
            MailBodyHost.Viewers = phone.NewMailViewer;
            var services = new PhoneServices(phone);
            PhoneLooks.Apply(PhoneLooks.Get(services));
            Shell = new PhoneShell(services);
            // An error nobody caught on the screen's thread is noted and said, and the app carries on, as on the PC.
            Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                PhoneBackground.Note("Something went wrong on the screen", e.Exception);
                Shell?.Tell("Something went wrong: " + e.Exception.GetBaseException().Message, problem: true);
                e.Handled = true;
            };
            Shell.Start();
            if (opening is { } open)
            {
                opening = null;
                open(Shell);
            }
        }
        var view = new ShellView { DataContext = Shell };
        View = view;
        return view;
    }
}
