using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Overview's Haven't been in touch: people with a Keep in touch choice not mailed or met for that long, each with
/// Write a mail (a draft in Mail) and Snooze 2 weeks (with Undo). Made only when someone is due, so a plain Overview
/// builds nothing for it.
/// </summary>
public sealed partial class OverviewTouchCard(AppServices services, IReadOnlyList<TouchDue> due, Action changed) : ObservableObject
{
    /// <summary>How many show; the longest ago first.</summary>
    public const int Shown = 5;

    public IReadOnlyList<OverviewTouchRow> Rows { get; } =
        [.. due.Take(Shown).Select(d => new OverviewTouchRow(d, DateOnly.FromDateTime(DateTime.Today)))];

    public string Title => "Haven't been in touch";

    public string More => due.Count > Shown ? $"And {due.Count - Shown} more in Contacts." : "";
    public bool HasMore => More.Length > 0;

    [ObservableProperty] public partial string Message { get; private set; } = "";

    [RelayCommand]
    private void Write(OverviewTouchRow row) =>
        Message = KeepInTouch.WriteTo(services, row.Person) ?? "The mail is open in Mail. Nothing goes until you click Send.";

    [RelayCommand]
    private void Snooze(OverviewTouchRow row)
    {
        KeepInTouch.Snooze(services, row.Person.Id, DateOnly.FromDateTime(DateTime.Today));
        changed();
    }

    [RelayCommand]
    private void Open(OverviewTouchRow row) => services.Go.Person(row.Person.Id);
}

/// <summary>One person on Haven't been in touch: who, and when it last was.</summary>
public sealed class OverviewTouchRow(TouchDue due, DateOnly today)
{
    public Person Person => due.Person;
    public string Name => due.Person.Name;
    public string Line => PeopleNotes.LastText(due.Last, today) + $" · {PeopleNotes.KeepInTouchLabel(due.Person.KeepInTouchMonths).ToLowerInvariant()}";
}
