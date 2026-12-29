using Webignite.Data;

namespace Webignite.Services;

/// <summary>
/// What is being written in the chat and not sent: it waits while the chat window is closed, and the words also while
/// Ignis is. Files added to it are held in memory only, so closing Ignis says when there are some.
/// </summary>
public sealed class ChatDraft(LocalStore store)
{
    private const string Name = "chat-draft";
    private string? text;
    private string? kept;

    public string Text
    {
        get => text ??= kept = store.GetSetting<string>(Name) ?? "";
        set => text = value;
    }

    public List<(string Name, byte[] Data)> Files { get; } = [];

    /// <summary>Keeps the words on this PC, when they changed: as the chat closes, and as Ignis does.</summary>
    public void Keep()
    {
        if (text is null || text == kept)
            return;
        store.SetSetting(Name, text);
        kept = text;
    }
}
