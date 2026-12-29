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

    private static Control MainView()
    {
        if (Shell is null)
        {
            var phone = Phone ?? throw new InvalidOperationException("The Android app sets PhoneApp.Phone before it starts.");
            MailBodyHost.Viewers = phone.NewMailViewer;
            PhoneServices services;
            try
            {
                services = new PhoneServices(phone);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // What Ignis keeps here can't be opened, mostly because its key isn't this phone's. Said on a screen
                // of its own: thrown on, Android would close Ignis each time it is opened, without a word.
                return CantStart(e);
            }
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

    internal static Control CantStart(Exception problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        static TextBlock Words(string text, string? look = null)
        {
            var words = new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            if (look is not null)
                words.Classes.Add(look);
            return words;
        }
        var page = new Border
        {
            Padding = new Thickness(28, 64, 28, 28),
            Child = new ScrollViewer
            {
                Content = new StackPanel
                {
                    Spacing = 14,
                    Children =
                    {
                        Words("Ignis can't open what it keeps on this phone", "h1"),
                        Words("It is locked with a key that only this phone holds, and that key doesn't open it. This happens when Ignis's data was copied over from another phone."),
                        Words("Close Ignis and open it again. If this is still here, start afresh: open Android's Settings, Apps, Ignis, Storage, and tap Clear storage. Then open Ignis and sign in from your PC again. Nothing on your PC or in your mailboxes is lost."),
                        Words(problem.GetBaseException().Message, "muted"),
                    },
                },
            },
        };
        page[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Canvas");
        return page;
    }
}
