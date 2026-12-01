using Webignite.Core.Layout;

namespace Webignite.Desktop;

/// <summary>Adding and removing the person's own colours in the shared list (<see cref="ColourLibrary"/>), each with Undo.</summary>
public static class MyColours
{
    /// <summary>Adds a colour to the person's own; false when it was in the list already.</summary>
    public static bool Add(AppServices services, string colour, Action? changed = null)
    {
        var before = services.Settings.ColourLibrary;
        var after = ColourLibrary.Add(before, colour);
        if (ReferenceEquals(after, before) || ColourLibrary.Hex(colour) is not { } hex)
            return false;
        services.Settings.ColourLibrary = after;
        changed?.Invoke();
        services.OfferUndo($"Added {hex} to your colours", () =>
        {
            services.Settings.ColourLibrary = ColourLibrary.Remove(services.Settings.ColourLibrary, hex).Settings;
            changed?.Invoke();
        });
        return true;
    }

    /// <summary>Takes one of the person's colours off the list. Things in that colour keep it; Undo puts it back where it was.</summary>
    public static void Remove(AppServices services, string colour, Action? changed = null)
    {
        var (after, removed, at) = ColourLibrary.Remove(services.Settings.ColourLibrary, colour);
        if (removed is null)
            return;
        services.Settings.ColourLibrary = after;
        changed?.Invoke();
        services.OfferUndo($"Took {removed.Name} off your colours", () =>
        {
            services.Settings.ColourLibrary = ColourLibrary.Restore(services.Settings.ColourLibrary, removed, at);
            changed?.Invoke();
        });
    }
}
