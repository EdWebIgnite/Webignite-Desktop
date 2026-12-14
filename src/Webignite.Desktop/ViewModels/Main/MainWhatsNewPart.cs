using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// What's new: after an update, a small card over the app with the newest note (<see cref="WhatsNew"/>), shown once
/// on this PC. Settings, Help and what's new shows the same note to read again.
/// </summary>
public sealed partial class MainWhatsNewPart(AppServices services) : ObservableObject
{
    /// <summary>Whether the note is offered at all: set by the app as it starts, so tests and the screenshot tool open without it.</summary>
    public static bool OfferAtStart { get; set; }

    [ObservableProperty] public partial bool Showing { get; private set; }

    public WhatsNewNote Note => WhatsNew.Newest;

    /// <summary>At start: the newest note if this PC hasn't seen it. A fresh install takes it as seen.</summary>
    public void OfferIfNew()
    {
        if (OfferAtStart)
            Offer();
    }

    /// <summary>The newest note if this PC hasn't seen it; on demo data, never.</summary>
    public void Offer()
    {
        if (services.IsDemo)
            return;
        if (WhatsNew.ToShow(services.Settings.WhatsNewSeen, DemoLoader.IsEmpty(services)) is null)
            services.Settings.WhatsNewSeen = Note.Id;
        else
            Show();
    }

    /// <summary>Shows the note. For Settings and the screenshot tool too.</summary>
    public void Show() => Showing = true;

    [RelayCommand]
    private void Close()
    {
        services.Settings.WhatsNewSeen = Note.Id;
        Showing = false;
    }
}
