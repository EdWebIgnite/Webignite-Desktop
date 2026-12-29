using Webignite.Core.Phone;
using Webignite.Data;

namespace Webignite.Phone;

/// <summary>
/// What was changed on the phone and hasn't been done by the PC yet. Kept in the phone's database, so it goes even when
/// there was no signal, or Ignis was closed straight after.
/// </summary>
public sealed class PhoneQueue(LocalStore store, TimeProvider clock)
{
    private const string Name = "phone-changes";

    // The app and the look in the background can both come here.
    private static readonly Lock Writing = new();

    public IReadOnlyList<PhoneChange> Waiting() => store.GetSetting<List<PhoneChange>>(Name) ?? [];

    public void Add(PhoneChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (Writing)
            Keep([.. Waiting(), change]);
    }

    /// <summary>Undo, before it went: as if it was never done. False once it's too late.</summary>
    public bool TakeBack(string id)
    {
        lock (Writing)
        {
            var here = Waiting();
            var left = here.Where(c => c.Id != id).ToList();
            if (left.Count == here.Count)
                return false;
            Keep(left);
            return true;
        }
    }

    /// <summary>What may go to the PC: everything whose Undo has passed, or all of it when Ignis is being put away.</summary>
    public IReadOnlyList<PhoneChange> Ready(bool all = false)
    {
        var until = clock.GetUtcNow() - PhoneChanges.UndoFor;
        // In order: nothing goes ahead of one made before it that can still be undone.
        return [.. Waiting().TakeWhile(c => all || c.At <= until)];
    }

    /// <summary>Lets go of what the PC answered; hands back the answers that say it couldn't be done, once each.</summary>
    public IReadOnlyList<PhoneAnswer> Settle(IReadOnlyList<PhoneAnswer> answers)
    {
        ArgumentNullException.ThrowIfNull(answers);
        lock (Writing)
        {
            var here = Waiting().ToDictionary(c => c.Id, StringComparer.Ordinal);
            var answered = answers.Where(a => here.Remove(a.Id)).ToList();
            if (answered.Count > 0)
                Keep([.. here.Values.OrderBy(c => c.At)]);
            return [.. answered.Where(a => a.Problem is not null)];
        }
    }

    private void Keep(List<PhoneChange> changes) => store.SetSetting(Name, changes);
}
