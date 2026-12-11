using System.Text.Json;
using Webignite.Core.Projects;
using Webignite.Core.Sync;

namespace Webignite.Services;

// My tasks for my phone (MyWorkCopy): the PC sends its person's copy once a phone was signed in from it, the phone
// keeps the copies it takes, and a PC never takes one in, so neither PC shows the other person's own projects.
public sealed partial class SyncService
{
    /// <summary>On a PC: set once a phone was signed in from it, so its person's tasks go to the server for the phone.</summary>
    public const string MyWorkToPhoneName = "my-work-to-phone";

    /// <summary>On the phone: the copies taken in, by whose they are.</summary>
    public const string MyWorkName = "my-work";

    /// <summary>From now on this PC sends its person's tasks with each full sync, for the phone signed in from it.</summary>
    public void SendMyWorkToPhone() => store.SetSetting(MyWorkToPhoneName, true);

    public bool SendsMyWork => store.GetSetting<bool>(MyWorkToPhoneName);

    /// <summary>This person's tasks as their PC last sent them, on the phone; null before any came.</summary>
    public MyWorkCopy? MyWorkOf(string personId) =>
        store.GetSetting<Dictionary<string, MyWorkCopy>>(MyWorkName)?.GetValueOrDefault(personId);

    private IEnumerable<Out> OutgoingMyWork()
    {
        if (!SendsMyWork || store.GetSetting<TeamSettings>(TeamName) is not { Me: { } me } team)
            return [];
        var copy = MyWorkCopies.Make(me.Id, store.ListProjectTasks(), store.ListProjects(), store.ListTasks(), team.NameOf);
        return [Make(SyncKinds.MyWork, me.Id, copy)];
    }

    private Taken TakeInMyWork(string id, string json)
    {
        // A PC doesn't show anyone's copy: your own tasks are on it already, and your partner's are theirs.
        if (OnlyTakes is null)
            return Taken.Same;
        if (JsonSerializer.Deserialize<MyWorkCopy>(json, RecordLock.Json) is not { } copy || copy.Of != id)
            return Taken.Unreadable;
        var all = store.GetSetting<Dictionary<string, MyWorkCopy>>(MyWorkName) ?? new Dictionary<string, MyWorkCopy>(StringComparer.Ordinal);
        all[id] = copy;
        store.SetSetting(MyWorkName, all);
        return Taken.Changed;
    }
}
