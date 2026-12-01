using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;

namespace Webignite.Desktop.ViewModels;

// The person's notes, the PA's little black book: what to remember about them (a line each), their own assistant,
// their birthday, how often to keep in touch, and when they were last in touch (from mail and the diaries, read off
// the screen's thread). The rules are PeopleNotes in Core.
public sealed partial class ContactsViewModel
{
    /// <summary>The Keep in touch every… choices, the same list each time so the drop-down keeps its pick.</summary>
    public static IReadOnlyList<Choice<int>> TouchChoices { get; } = [.. PeopleNotes.KeepInTouchChoices.Select(c => new Choice<int>(c.Label, c.Months))];

    public static IReadOnlyList<int> BirthdayDays { get; } = [.. Enumerable.Range(1, 31)];

    public static IReadOnlyList<string> BirthdayMonths => PeopleNotes.Months;

    [ObservableProperty] public partial string EditPreferences { get; set; } = "";
    [ObservableProperty] public partial string EditAssistantName { get; set; } = "";
    [ObservableProperty] public partial string EditAssistantEmail { get; set; } = "";
    [ObservableProperty] public partial string EditAssistantPhone { get; set; } = "";
    [ObservableProperty] public partial int? EditBirthdayDay { get; set; }
    [ObservableProperty] public partial string? EditBirthdayMonth { get; set; }
    [ObservableProperty] public partial string EditBirthdayYear { get; set; } = "";
    [ObservableProperty] public partial Choice<int>? EditKeepInTouch { get; set; }

    /// <summary>"Last in touch 3 weeks ago", worked out once the person is open.</summary>
    [ObservableProperty] public partial string LastInTouchText { get; private set; } = "";

    /// <summary>Done once the open person's last time in touch is worked out, for tests and the screenshot tool.</summary>
    public Task LastInTouchLoaded { get; private set; } = Task.CompletedTask;

    private int touching;

    private void ShowNotes(Person person)
    {
        EditPreferences = string.Join("\n", person.Preferences);
        EditAssistantName = person.Assistant?.Name ?? "";
        EditAssistantEmail = person.Assistant?.Email ?? "";
        EditAssistantPhone = person.Assistant?.Phone ?? "";
        EditBirthdayDay = person.Birthday?.Day;
        EditBirthdayMonth = person.Birthday is { } b ? PeopleNotes.Months[b.Month - 1] : null;
        EditBirthdayYear = person.Birthday?.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        EditKeepInTouch = TouchChoices.FirstOrDefault(c => c.Value == person.KeepInTouchMonths) ?? TouchChoices[0];
        LastInTouchText = "";
        LastInTouchLoaded = services.Contacts.Get(person.Id) is null ? Task.CompletedTask : LoadLastInTouch(person, ++touching);
        LastInTouchLoaded.Forget("Working out when you were last in touch");
    }

    private async Task LoadLastInTouch(Person person, int run)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var last = await Task.Run(() => KeepInTouch.LastInTouch(services, [person], today));
        if (run != touching || open?.Id != person.Id)
            return;
        LastInTouchText = PeopleNotes.LastText(last.GetValueOrDefault(person.Id), today);
    }

    /// <summary>The birthday as picked, or the problem with it.</summary>
    private (Birthday? Birthday, string? Problem) TypedBirthday() =>
        PeopleNotes.Make(EditBirthdayDay, EditBirthdayMonth is { } month ? PeopleNotes.Months.ToList().IndexOf(month) + 1 : null, EditBirthdayYear);

    private PersonAssistant? TypedAssistant() => new PersonAssistant(EditAssistantName, EditAssistantEmail, EditAssistantPhone) is { IsEmpty: false } a ? a : null;

    // The notes as typed, over the person shown.
    private Person WithNotes(Person person) => person with
    {
        Preferences = [EditPreferences],
        Assistant = TypedAssistant(),
        Birthday = TypedBirthday().Birthday ?? (TypedBirthday().Problem is null ? null : open?.Birthday),
        KeepInTouchMonths = EditKeepInTouch?.Value ?? 0,
    };

    [RelayCommand]
    private void ClearBirthday()
    {
        EditBirthdayDay = null;
        EditBirthdayMonth = null;
        EditBirthdayYear = "";
    }

    /// <summary>Whether the notes on screen differ from the person as shown.</summary>
    private static bool NotesDiffer(Person edited, Person before) =>
        !edited.Preferences.SequenceEqual(before.Preferences) || edited.Assistant != before.Assistant
        || edited.Birthday != before.Birthday || edited.KeepInTouchMonths != before.KeepInTouchMonths;
}
