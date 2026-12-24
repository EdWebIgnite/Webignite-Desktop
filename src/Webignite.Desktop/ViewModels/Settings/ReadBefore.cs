using System.Text.Json;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// What a list in Settings showed when it was last read, so it is only made again when what is saved has changed since:
/// somebody typing in one of its rows isn't thrown out of the box by every sync.
/// </summary>
internal sealed class ReadBefore
{
    private string? last;

    /// <summary>True when this is what was read before; otherwise it is remembered as read now.</summary>
    public bool IsSame(object saved)
    {
        var now = JsonSerializer.Serialize(saved, saved.GetType());
        if (now == last)
            return true;
        last = now;
        return false;
    }

    /// <summary>What this page saved itself: its rows show it already.</summary>
    public void Take(object saved) => IsSame(saved);
}
