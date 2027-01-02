using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>
/// A small window holding one tool, opened from the ribbon or the menu beside whatever page is open. Each tool has one
/// window; closing it lets go of the tool and everything it held.
/// </summary>
public sealed class ToolWindow : Window
{
    public ToolWindow(ToolKind kind, ToolsViewModel tools)
    {
        Kind = kind;
        Tools = tools;
        // The window shows one tool, so that tool is all it builds.
        DataContext = tools.For(kind);
        // Closing lets go of the tool and everything it held, whichever tool this was.
        Closed += (_, _) => tools.Dispose();
        Title = TitleOf(kind);
        Width = kind switch
        {
            ToolKind.Calculator => 380,
            ToolKind.Passwords => 460,
            ToolKind.Colours => 480,
            ToolKind.Qr => 620,
            ToolKind.WebHelpers => 720,
            ToolKind.Dns => 760,
            ToolKind.Domains => 560,
            ToolKind.PageCapture => 1180,
            ToolKind.Browser => 1280,
            ToolKind.Ruler => 440,
            ToolKind.Snippets => 480,
            ToolKind.ScreenText => 520,
            ToolKind.Compare => 1180,
            ToolKind.Duplicates or ToolKind.Tidy => 900,
            ToolKind.Letters => 1320,
            ToolKind.Logos => 640,
            ToolKind.Social => 700,
            ToolKind.Design => 1240,
            ToolKind.MoneySums or ToolKind.Clock or ToolKind.Converter => 440,
            ToolKind.Launcher => 480,
            _ => 640,
        };
        MinWidth = 340;
        // A tool that needs room fills a window of its own size; the others are as tall as what is in them.
        if (Fills)
        {
            Height = 800;
            MinHeight = 420;
        }
        else
        {
            SizeToContent = SizeToContent.Height;
            MaxHeight = 860;
        }
        CanResize = true;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = this.TryFindResource("Canvas", out var canvas) && canvas is IBrush brush ? brush : Brushes.WhiteSmoke;
        Control view = kind switch
        {
            ToolKind.Calculator => new CalculatorView(),
            ToolKind.Passwords => new PasswordView(),
            ToolKind.Colours => new ColourView(),
            ToolKind.Qr => new QrView(),
            ToolKind.WebHelpers => new WebHelpersView(),
            ToolKind.Dns => new DnsView(),
            ToolKind.Domains => new DomainFreeView(),
            ToolKind.PageCapture => new PageCaptureView(),
            ToolKind.Browser => new BrowserView(),
            ToolKind.Ruler => new RulerView(),
            ToolKind.Snippets => new SnippetsView(),
            ToolKind.ScreenText => new ScreenTextView(),
            ToolKind.Compare => new CompareView(),
            ToolKind.Duplicates => new DuplicatesView(),
            ToolKind.Tidy => new TidyView(),
            ToolKind.Letters => new LettersView(),
            ToolKind.Logos => new LogosView(),
            ToolKind.Social => new SocialView(),
            ToolKind.Design => new DesignView(),
            ToolKind.MoneySums => new MoneySumsView(),
            ToolKind.Launcher => new LauncherView(),
            ToolKind.Clock => new ClockView(),
            ToolKind.Converter => new ConverterView(),
            _ => new ImagesView(),
        };
        view.Margin = new Thickness(18, 16);
        View = view;
        Content = Fills ? view : new ScrollViewer { Content = view, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    public ToolKind Kind { get; }

    /// <summary>
    /// Esc closes the window, as it does the file picker and pictures, unless something inside used it first: a
    /// list or menu that was open, a box clearing itself. Popups and flyouts are windows of their own, so Esc there
    /// closes only them. The Browser stays: Esc there is for the page or the address box, and closing it would lose
    /// every tab.
    /// </summary>
    protected override void OnKeyDown(Avalonia.Input.KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Kind == ToolKind.Browser || e.Key != Avalonia.Input.Key.Escape || e.KeyModifiers != Avalonia.Input.KeyModifiers.None)
            return;
        e.Handled = true;
        Close();
    }

    /// <summary>The tool's own screen inside the window.</summary>
    public Control View { get; }

    /// <summary>True for a tool that needs room (a web page, two files side by side, a long list): it fills a big window that stands on its own.</summary>
    public bool Fills => Kind is ToolKind.PageCapture or ToolKind.Browser or ToolKind.Compare or ToolKind.Duplicates or ToolKind.Tidy or ToolKind.Letters or ToolKind.Design;

    public ToolsViewModel Tools { get; }

    /// <summary>The window's title: the tool's name as the ribbon and its area's page have it.</summary>
    public static string TitleOf(ToolKind kind) => ToolCatalogue.Of(kind).Title;
}
