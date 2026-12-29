namespace Webignite.Data;

/// <summary>
/// Everything Claude and ChatGPT changed, newest first: who, when, what. When they replaced a piece of writing (a
/// description, a note, notes on a client or a person) or a client's email or name, the old value is kept here so
/// Settings, Claude and ChatGPT can put it back. Kept to the last few hundred.
/// </summary>
public static partial class AssistantLog
{
    private const string Name = "assistant-log";
    public const int Keep = 300;

    /// <summary>
    /// One change. <see cref="Field"/> says what <see cref="Before"/> (and <see cref="BeforeHtml"/> for formatted
    /// writing) was, when there is something to put back.
    /// </summary>
    public sealed record Entry(string Id, DateTimeOffset At, string Who, string Area, string RecordId, string What,
        string? Field = null, string? Before = null, string? BeforeHtml = null, bool PutBack = false)
    {
        public bool CanPutBack => Field is not null && !PutBack;
    }

    public static IReadOnlyList<Entry> List(LocalStore store) => store.GetSetting<List<Entry>>(Name) ?? [];

    public static Entry Add(LocalStore store, DateTimeOffset at, string who, string area, string recordId, string what,
        string? field = null, string? before = null, string? beforeHtml = null)
    {
        var entry = new Entry(Guid.CreateVersion7().ToString("N"), at, who, area, recordId, Named(store, what), field, before, beforeHtml);
        store.ChangeSetting<List<Entry>>(Name, now => Kept([entry, .. now ?? []], at));
        return entry;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\b[0-9a-f]{32}\b(?:/\d{4}-\d\d-\d\d)?")]
    private static partial System.Text.RegularExpressions.Regex Id();

    /// <summary>An assistant may point at something by its id; the line says its name instead, for the person to read.</summary>
    private static string Named(LocalStore store, string what) => Id().Replace(what, m => NameOf(store, m.Value) is { Length: > 0 } name ? name : m.Value);

    private static string? NameOf(LocalStore store, string id) =>
        store.GetProjectTask(id)?.Title
        ?? store.ListTasks().FirstOrDefault(t => t.Id == id)?.Title
        ?? store.ListProjects().FirstOrDefault(p => p.Id == id)?.Name
        ?? store.GetEvent(id)?.Title
        ?? (store.ListNotes().FirstOrDefault(n => n.Id == id) is { } note ? Webignite.Core.Notes.NoteRules.Name(note) : null)
        ?? store.GetClient(id)?.Name
        ?? store.GetContact(id)?.Name
        ?? store.ListRenewals().FirstOrDefault(r => r.Id == id)?.Name
        ?? store.ListHeadings().FirstOrDefault(h => h.Id == id)?.Name;

    /// <summary>How long writing that can still be put back is kept, however many changes come after it.</summary>
    public static readonly TimeSpan KeepPutBackFor = TimeSpan.FromDays(90);

    /// <summary>The most kept at all, so a runaway can't grow the setting without end.</summary>
    public const int KeepAtMost = 2000;

    /// <summary>
    /// The newest <see cref="Keep"/>, plus anything older that can still be put back and is under 90 days old. So a
    /// flood of small changes can't push out the old text of something replaced, which would amount to deleting it.
    /// </summary>
    public static List<Entry> Kept(IReadOnlyList<Entry> newestFirst, DateTimeOffset now) =>
        newestFirst.Where((e, i) => i < Keep || (e.CanPutBack && now - e.At < KeepPutBackFor)).Take(KeepAtMost).ToList();

    /// <summary>Marks a change as put back, so it isn't offered again.</summary>
    public static void MarkPutBack(LocalStore store, string id) =>
        store.ChangeSetting<List<Entry>>(Name, now => [.. (now ?? []).Select(e => e.Id == id ? e with { PutBack = true } : e)]);
}
