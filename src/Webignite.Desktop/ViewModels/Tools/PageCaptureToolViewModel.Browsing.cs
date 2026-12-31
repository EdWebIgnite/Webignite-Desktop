using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Web;

namespace Webignite.Desktop.ViewModels;

// What a tab of the Browser adds to the page view it shares with Page to PDF or picture: back, forward, reload,
// a search when what was typed isn't an address, and the tools that act on the page it is on.
public sealed partial class PageCaptureToolViewModel
{
    /// <summary>True for the Browser tool: words typed in the address box are searched for instead of refused.</summary>
    public bool Browses { get; init; }

    private WantedWindow? wanted;

    /// <summary>This tab is the window a page asked for: it opens by itself what that page wants shown.</summary>
    public WantedWindow? For
    {
        init
        {
            wanted = value;
            if (value?.Address is { } address && IsWeb(address))
                CaptureAddress = address.AbsoluteUri;
        }
    }

    /// <summary>The page wants a window of its own, for the Browser round it to make a tab for.</summary>
    public event Action<WantedWindow>? WindowWanted;

    /// <summary>The page is done with the tab it asked for.</summary>
    public event Action? CloseWanted;

    private void OnWindowWanted(WantedWindow window)
    {
        if (WindowWanted is { } someone)
            someone(window);
        else
            OpenHere(window);
    }

    private void OnCloseWanted() => CloseWanted?.Invoke();

    /// <summary>No tab could be made for it, so the link opens over the page that asked.</summary>
    public void OpenHere(WantedWindow window)
    {
        window.Refuse();
        if (window.Address is { } address && IsWeb(address))
            browser?.Open(address);
    }

    /// <summary>Says something in the line under the address.</summary>
    public void Say(string words, bool problem = false)
    {
        CaptureProblem = problem;
        CaptureNote = words;
    }

    /// <summary>Esc in the address box: what was typed goes, and the page's own address is back.</summary>
    public void PutAddressBack()
    {
        if (capturePage is not null)
            CaptureAddress = capturePage.AbsoluteUri;
    }

    public static bool KeepsPasswords => !Here.IsMac;

    /// <summary>Clear the passwords kept here as well, not only the sign-ins.</summary>
    [ObservableProperty] public partial bool ForgetPasswords { get; set; }

    /// <summary>Clears the cookies and sign-ins of every site opened in the Browser.</summary>
    [RelayCommand]
    private async Task ForgetSites()
    {
        if (browser is not { } open || !browserStarted)
            return;
        Say(await open.ForgetAsync(ForgetPasswords)
            ? (ForgetPasswords ? "Cleared the cookies, sign-ins and passwords kept in this Browser." : "Cleared the cookies and sign-ins. You are signed out of every site in this Browser.")
            : "This browser can't clear them.");
        ForgetPasswords = false;
    }

    /// <summary>Opens what was typed: the address, or for the Browser tool a search for the words.</summary>
    [RelayCommand]
    private void Browse()
    {
        if (browserGone)
        {
            typedEarly = true;
            StartAgainAsync().Forget("Starting the browser again", tell: true);
            return;
        }
        if (browser is null || !browserStarted)
        {
            // Asked for before the browser is up: it opens once it is.
            typedEarly = true;
            return;
        }
        if (CaptureWorking)
            return;
        if (Browsing.Destination(CaptureAddress) is { } address)
            browser.Open(address);
    }

    [RelayCommand]
    private Task Back() => StepAsync(-1);

    [RelayCommand]
    private Task Forward() => StepAsync(1);

    private async Task StepAsync(int by)
    {
        if (browser is not { } open || !browserStarted || CaptureWorking)
            return;
        // WebView2 steps itself, at once; a browser that can't goes by its history through the developer tools.
        if (open.Step(by))
            return;
        if (Browsing.HistoryStep(await open.DevToolsAsync("Page.getNavigationHistory", "{}"), by) is { } entry)
            await open.DevToolsAsync("Page.navigateToHistoryEntry", Browsing.GoToMessage(entry));
    }

    [RelayCommand]
    private async Task Reload()
    {
        if (browserGone)
        {
            await StartAgainAsync();
            return;
        }
        if (browser is not { } open || !browserStarted || CaptureWorking)
            return;
        // A page that didn't open is asked for again; the browser itself would load what was there before it.
        if (failedPage is { } failed)
            open.Open(failed);
        else if (capturePage is not null && !open.Reload())
            await open.DevToolsAsync("Page.reload", "{}");
    }

    /// <summary>Looks the site on screen over in Site check: its domain, certificate, mail set-up.</summary>
    [RelayCommand]
    private void CheckThisSite()
    {
        if ((capturePage ?? Browsing.Destination(CaptureAddress)) is not { } address)
            return;
        services.Go.SiteCheck(address.IdnHost);
        services.Go.MainToFront();
    }

    public static bool CanPickColour => Here.HasScreenTools;

    /// <summary>Freezes the screen to pick a colour off the page; its code is copied.</summary>
    [RelayCommand]
    private void PickPageColour() => services.Go.PickColour();

    /// <summary>The open page in the PC's normal browser, where saved passwords and extensions are.</summary>
    [RelayCommand]
    private void OpenOutside()
    {
        if ((capturePage ?? Browsing.Destination(CaptureAddress)) is { } address)
            AppServices.OpenInBrowser(address).Forget("Opening a page in the normal browser", tell: true);
    }
}
