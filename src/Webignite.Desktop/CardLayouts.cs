using Webignite.Core.Layout;

namespace Webignite.Desktop;

/// <summary>
/// The cards on Overview and My day as the person laid them out (<see cref="CardLayout"/>): changed here, so every
/// card on screen, and the pages that offer hidden cards back, hear of it at once.
/// </summary>
public static class CardLayouts
{
    /// <summary>Any card's layout changed.</summary>
    public static event Action? Changed;

    public static CardLayout Now => App.Services?.Settings.CardLayout ?? new CardLayout();

    /// <summary>Changes the kept layout and tells everyone listening.</summary>
    public static void Change(Func<CardLayout, CardLayout> change)
    {
        if (App.Services is not { } services)
            return;
        services.Settings.CardLayout = change(services.Settings.CardLayout);
        Changed?.Invoke();
    }
}
