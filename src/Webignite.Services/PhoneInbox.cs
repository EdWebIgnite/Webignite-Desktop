using Webignite.Core.Phone;
using Webignite.Data;

namespace Webignite.Services;

/// <summary>
/// On a PC: what my phones changed that is still to be done here, and the answers to what was. Kept in the database, so
/// a change that came in just before Ignis closed is done when it opens again, and none is done twice.
/// </summary>
public sealed class PhoneInbox(LocalStore store)
{
    private const string ToDoName = "phone-changes-to-do";
    private const string AnswersName = "phone-changes-answered";

    // Filled by the sync while the app works through it.
    private static readonly Lock Writing = new();

    public IReadOnlyList<PhoneChange> ToDo() => store.GetSetting<List<PhoneChange>>(ToDoName) ?? [];

    public IReadOnlyList<PhoneAnswer> Answers() => store.GetSetting<List<PhoneAnswer>>(AnswersName) ?? [];

    /// <summary>Keeps the changes not seen before, in the order they were made; true when there were any.</summary>
    public bool Add(IReadOnlyList<PhoneChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        lock (Writing)
        {
            var here = ToDo();
            var known = here.Select(c => c.Id).Concat(Answers().Select(a => a.Id)).ToHashSet(StringComparer.Ordinal);
            var fresh = changes.Where(c => known.Add(c.Id)).ToList();
            if (fresh.Count == 0)
                return false;
            store.SetSetting(ToDoName, here.Concat(fresh).ToList());
            return true;
        }
    }

    public void Answer(PhoneAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        lock (Writing)
        {
            store.SetSetting(AnswersName, Answers().Where(a => a.Id != answer.Id).Append(answer).TakeLast(PhoneChanges.AnswersKept).ToList());
            store.SetSetting(ToDoName, ToDo().Where(c => c.Id != answer.Id).ToList());
        }
    }
}
