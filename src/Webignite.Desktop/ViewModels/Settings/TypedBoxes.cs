namespace Webignite.Desktop.ViewModels;

/// <summary>
/// A few boxes in Settings with a Save button of their own. Settings reads itself again when it is gone back to and
/// when a sync brings changes; boxes somebody typed in and hasn't saved are left as they are then, and closing Ignis
/// says so. <paramref name="now"/> gives what the boxes hold, as one piece of text to compare.
/// </summary>
internal sealed class TypedBoxes(string name, Func<string> now)
{
    private string? read;

    /// <summary>What they are, for the note on closing: "the email wording".</summary>
    public string Name => name;

    public bool IsTyped => read is not null && read != now();

    /// <summary>Reads the saved settings into the boxes, unless something typed there isn't saved yet.</summary>
    public void Read(Action load)
    {
        if (IsTyped)
            return;
        load();
        read = now();
    }

    /// <summary>What the boxes hold now is what is saved.</summary>
    public void Kept() => read = now();
}
