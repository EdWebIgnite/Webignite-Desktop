using Webignite.Core.Calendar;
using Webignite.Core.Phone;
using Webignite.Data;

namespace Webignite.Services;

/// <summary>
/// Where the calendar's changes are made: in Google first for an entry read from there. Each says what's wrong, or null;
/// one that can't be reached throws <see cref="HttpRequestException"/>, and the change is tried again later.
/// </summary>
public interface IPhoneDiary
{
    /// <summary>The diary a new entry goes in, when there's more than one.</summary>
    string? Diary { get; }

    Task<(CalendarEvent? Added, string? Problem)> AddAsync(CalendarEvent entry);
    Task<string?> ChangeAsync(CalendarEvent changed);
    Task<string?> DeleteAsync(CalendarEvent entry);
}

/// <summary>
/// What only a PC can do for a quote or invoice made on the phone, as Xero is signed in to there: put it in Xero as a
/// draft, and email it from there with an invoice approved first. Says what's wrong, or null; when Xero can't be
/// reached it throws <see cref="HttpRequestException"/>, and it is tried again later.
/// </summary>
public interface IPhoneXero
{
    Task<string?> ToXeroAsync(string documentId);

    /// <param name="asked">When it was asked for on the phone: one emailed since then isn't emailed again.</param>
    Task<string?> EmailAsync(string documentId, string? to, string? cc, DateTimeOffset asked);
}

/// <summary>What was done of my phone's changes: whether any task, calendar entry, quote or invoice changed, and whether some still wait.</summary>
public sealed record PhoneChangesDone(bool Tasks, bool Calendar, bool Documents, bool Waiting);

/// <summary>
/// On a PC: does what my phone changed (<see cref="PhoneInbox"/>) to the real tasks and calendar, as stored now, in the
/// order it was done on the phone, and what it asked of Xero, and keeps an answer to each for the phone.
/// </summary>
/// <param name="projects">One of its own, so a tick on the phone doesn't offer Undo on the PC's screen.</param>
public sealed class PhoneChangesTaker(LocalStore store, ProjectService projects, IPhoneDiary diary, IPhoneXero xero)
{
    private readonly PhoneInbox inbox = new(store);

    public async Task<PhoneChangesDone> ApplyAsync()
    {
        bool tasks = false, calendar = false, documents = false;
        // While Xero or Google can't be reached, what is for it waits, in its order, and so does anything about the same
        // thing. The rest goes on: a ticked task has nothing to do with either.
        bool xeroAway = false, googleAway = false;
        var waiting = new HashSet<string>(StringComparer.Ordinal);
        foreach (var asked in inbox.ToDo())
        {
            // Something the phone added may have got another id here since (an entry Google keeps).
            var change = inbox.Answers().LastOrDefault(a => a.From == asked.Target && a.Became is not null) is { Became: { } became }
                ? asked with { Target = became } : asked;
            var answer = new PhoneAnswer { Id = change.Id };
            string? problem;
            var isDocument = change.Kind is PhoneChangeKind.ToXero or PhoneChangeKind.EmailFromXero;
            var isEntry = change.Kind is PhoneChangeKind.EntryAdd or PhoneChangeKind.EntryEdit or PhoneChangeKind.EntryDelete;
            if (isDocument && xeroAway || isEntry && googleAway || waiting.Contains(change.Target))
            {
                waiting.Add(change.Target);
                continue;
            }
            try
            {
                if (change.Kind == PhoneChangeKind.EntryAdd)
                {
                    (var added, problem) = await AddEntryAsync(change);
                    if (added is not null && added.Id != asked.Target)
                        answer = answer with { From = asked.Target, Became = added.Id };
                }
                else if (isDocument)
                    problem = store.Get(change.Target) is null ? "It's no longer on the PC."
                        : change.Kind == PhoneChangeKind.ToXero ? await xero.ToXeroAsync(change.Target) : await xero.EmailAsync(change.Target, change.To, change.Cc, change.At);
                else
                    problem = isEntry ? await ChangeEntryAsync(change) : ChangeTask(change);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
            {
                // Google or Xero can't be reached, or didn't answer in time: tried again later.
                xeroAway |= isDocument;
                googleAway |= isEntry;
                waiting.Add(change.Target);
                continue;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // Whatever else goes wrong is this one's own problem, said on the phone: the ones after it go on, and it
                // isn't tried again at every sync for ever.
                AppLog.Write("Doing what was changed on the phone", e);
                problem = $"Something went wrong on the PC ({e.Message}). Look there before trying it again.";
            }
            inbox.Answer(problem is null ? answer : answer with { Problem = problem, Name = change.Name });
            calendar |= isEntry && problem is null;
            tasks |= !isEntry && !isDocument && problem is null;
            // Even refused, it may be further along than it was: in Xero, or approved.
            documents |= isDocument;
        }
        return new PhoneChangesDone(tasks, calendar, documents, Waiting: waiting.Count > 0);
    }

    private string? ChangeTask(PhoneChange change)
    {
        var todo = store.ListTasks().FirstOrDefault(t => t.Id == change.Target);
        var task = todo is null ? projects.GetTask(change.Target) : null;
        switch (change.Kind)
        {
            case PhoneChangeKind.TaskAdd:
                if (todo is null)
                    store.SaveTask(PhoneChanges.NewTodo(change));
                return null;
            case PhoneChangeKind.TaskDone or PhoneChangeKind.TaskEdit when todo is not null:
                store.ChangeTask(todo.Id, t => PhoneChanges.On(t, change));
                return null;
            case PhoneChangeKind.TaskDone or PhoneChangeKind.TaskEdit when task is not null:
                var (saved, problems) = projects.ChangeTask(task.Id, t => PhoneChanges.On(t, change));
                return saved is null ? string.Join(" ", problems) : null;
            case PhoneChangeKind.TaskDelete:
                // Gone already is what was asked.
                if (todo is not null)
                    store.DeleteTask(todo.Id);
                else if (task is not null)
                    projects.DeleteTask(task.Id);
                return null;
            case PhoneChangeKind.TaskDone or PhoneChangeKind.TaskEdit:
                return "It's no longer on the PC.";
            default:
                return "Ignis on your PC needs an update first.";
        }
    }

    private async Task<(CalendarEvent? Added, string? Problem)> AddEntryAsync(PhoneChange change) =>
        store.GetEvent(change.Target) is { } there ? (there, null) : await diary.AddAsync(PhoneChanges.NewEntry(change, diary.Diary));

    private async Task<string?> ChangeEntryAsync(PhoneChange change)
    {
        var entry = store.GetEvent(change.Target);
        if (change.Kind == PhoneChangeKind.EntryDelete)
            return entry is null ? null : await diary.DeleteAsync(entry);
        return entry is null ? "It's no longer in the calendar on the PC." : await diary.ChangeAsync(PhoneChanges.On(entry, change));
    }
}
