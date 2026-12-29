using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>When a mail comes back or goes: the PC's quick choices, or a day and time of your own.</summary>
public sealed partial class PickTimeViewModel(PhoneShell shell, string title, string button, Action<DateTimeOffset> picked) : PhonePage(shell)
{
    public override string Title => title;

    public string Button => button;

    public IReadOnlyList<TimeChoice> Choices { get; } =
        [.. Snooze.Choices(shell.Services.Now, shell.Services.Clock.LocalTimeZone).Select(c => new TimeChoice(c.Label, c.When))];

    [ObservableProperty] public partial DateTimeOffset? Day { get; set; } = shell.Services.Now.Date.AddDays(1);

    [ObservableProperty] public partial TimeSpan? Time { get; set; } = TimeSpan.FromHours(8);

    [RelayCommand]
    private void Pick(TimeChoice choice) => Done(choice.When);

    [RelayCommand]
    private void PickOwn()
    {
        if (Day is not { } day || Time is not { } time)
            return;
        var clock = DateTime.SpecifyKind(day.Date + new TimeSpan(time.Hours, time.Minutes, 0), DateTimeKind.Unspecified);
        var when = new DateTimeOffset(clock, Services.Clock.LocalTimeZone.GetUtcOffset(clock));
        if (when <= Services.Now)
        {
            Say(when.ToString("ddd d MMM, HH:mm", CultureInfo.CurrentCulture) + " has already passed. Pick a later time.", problem: true);
            return;
        }
        Done(when);
    }

    private void Done(DateTimeOffset when)
    {
        Shell.Back();
        picked(when);
    }
}

public sealed record TimeChoice(string Label, DateTimeOffset When);
