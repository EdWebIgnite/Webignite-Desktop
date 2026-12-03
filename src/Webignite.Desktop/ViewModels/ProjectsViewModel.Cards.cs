using CommunityToolkit.Mvvm.Input;

namespace Webignite.Desktop.ViewModels;

/// <summary>My day's cards hidden with their cross, and the line that brings them back.</summary>
public sealed partial class ProjectsViewModel
{
    /// <summary>The cards on My day that can be hidden, by the name they are kept under.</summary>
    public static readonly IReadOnlyList<string> MyDayCards = ["myday.meetings", "myday.waiting"];

    private int HiddenCount => IsMyDay ? MyDayCards.Count(CardLayouts.Now.IsHidden) : 0;
    public bool HasHiddenCards => HiddenCount > 0;
    public string HiddenCardsText => HiddenCount == 1 ? "1 card hidden. Show it" : $"{HiddenCount} cards hidden. Show them";

    [RelayCommand]
    private void ShowHiddenCards() => CardLayouts.Change(layout => MyDayCards.Aggregate(layout, (l, key) => l.Hide(key, false)));

    private void CardsChanged()
    {
        OnPropertyChanged(nameof(HasHiddenCards));
        OnPropertyChanged(nameof(HiddenCardsText));
    }
}
