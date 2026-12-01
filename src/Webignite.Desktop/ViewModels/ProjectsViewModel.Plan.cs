using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Webignite.Desktop.ViewModels;

// My day's Plan my day: a preview of times for the tasks due soon, made only when clicked.
public partial class ProjectsViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlanDay))]
    public partial PlanDayPart? PlanDay { get; private set; }

    public bool HasPlanDay => PlanDay is not null;

    [RelayCommand]
    private void OpenPlanDay() => PlanDay ??= new PlanDayPart(services, () => PlanDay = null);
}
