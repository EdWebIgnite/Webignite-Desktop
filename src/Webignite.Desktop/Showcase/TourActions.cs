using Webignite.Core.Showcase;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Showcase;

/// <summary>What a tour step needs to see on screen.</summary>
public sealed class TourContext(MainViewModel main, AppServices services, Func<Func<bool>, Task<bool>> waitFor)
{
    public MainViewModel Main => main;
    public AppServices Services => services;

    /// <summary>Waits a little while for something to come true (a page reading its data), and says whether it did.</summary>
    public Task<bool> WaitFor(Func<bool> done) => waitFor(done);

    internal T Page<T>(Page page) where T : ViewModelBase => main.PageOf<T>(page);
}

/// <summary>
/// The things a tour step does on the demo, by the key a step names in <see cref="TourStep.Do"/>: open a list on a
/// card, switch the calendar's view, open a trip or a mail one at a time. Each only shows what the app already
/// has; nothing is sent, paid, booked or written to Xero, Google or ClickUp. An action can be done again (going
/// back a step) without harm, and returns what puts the page back as it was, run when the tour ends.
/// </summary>
public static class TourActions
{
    public static IReadOnlyDictionary<string, Func<TourContext, Task<Action?>>> All { get; } =
        new Dictionary<string, Func<TourContext, Task<Action?>>>(StringComparer.Ordinal)
        {
            ["morning.open"] = OpenMorning,
            ["planday.open"] = OpenPlanDay,
            ["mail.focus"] = FocusOnWantsTime,
            ["calendar.week"] = c => CalendarView(c, calendar => calendar.ShowWeekCommand.Execute(null)),
            ["calendar.fortnight"] = c => CalendarView(c, calendar => calendar.ShowFortnightCommand.Execute(null)),
            ["findtime.start"] = StartFindTime,
            ["trip.cornwall"] = OpenCornwall,
            ["money.cards"] = OpenCards,
            ["friday.open"] = OpenFriday,
            ["voice.split"] = SplitVoiceNote,
            ["projects.board"] = OpenBoard,
        };

    private static async Task<Action?> OpenMorning(TourContext c)
    {
        var page = c.Page<ProjectsViewModel>(Desktop.Page.Home);
        if (!await c.WaitFor(() => page.Morning is not null) || page.Morning is not { } morning)
            return null;
        if (morning.HasQuietLine && !morning.QuietOpen)
            morning.ToggleQuietCommand.Execute(null);
        if (morning.HasDiaryLine && !morning.DiaryOpen)
            morning.ToggleDiaryCommand.Execute(null);
        if (morning.CanOpenReceipts && !morning.ReceiptsOpen)
            morning.ToggleReceiptsCommand.Execute(null);
        return () =>
        {
            if (morning.QuietOpen)
                morning.ToggleQuietCommand.Execute(null);
            if (morning.DiaryOpen)
                morning.ToggleDiaryCommand.Execute(null);
            if (morning.ReceiptsOpen)
                morning.ToggleReceiptsCommand.Execute(null);
        };
    }

    private static Task<Action?> OpenPlanDay(TourContext c)
    {
        var page = c.Page<ProjectsViewModel>(Desktop.Page.Home);
        page.OpenPlanDayCommand.Execute(null);
        page.PlanDay?.PlanTodayCommand.Execute(null);
        return Task.FromResult<Action?>(() => page.PlanDay?.CloseCommand.Execute(null));
    }

    private static async Task<Action?> FocusOnWantsTime(TourContext c)
    {
        var mail = c.Page<MailViewModel>(Desktop.Page.Mail);
        if (mail.FocusPart.IsOn)
            return null;
        if (!await c.WaitFor(() => mail.Categories.Any(k => k.Name == "Wants time")))
            return null;
        mail.FocusPart.Start(mail.Categories.First(k => k.Name == "Wants time"));
        await c.WaitFor(() => mail.Reader is { IsLoading: false });
        return () =>
        {
            if (mail.FocusPart.IsOn)
                mail.FocusPart.Leave();
        };
    }

    private static Task<Action?> CalendarView(TourContext c, Action<CalendarViewModel> show)
    {
        var calendar = c.Page<CalendarViewModel>(Desktop.Page.Calendar);
        show(calendar);
        return Task.FromResult<Action?>(() => calendar.ShowMonthCommand.Execute(null));
    }

    private static Task<Action?> StartFindTime(TourContext c)
    {
        var find = c.Page<FindTimeViewModel>(Desktop.Page.FindTime);
        find.Start(new FindTimeStart
        {
            PeopleIds = [.. find.People.Select(p => p.Id)],
            Title = "The Salt Road: launch catch-up",
            Minutes = 30,
        });
        return Task.FromResult<Action?>(null);
    }

    private static Task<Action?> OpenCornwall(TourContext c)
    {
        c.Services.Go.Trip("demo-trip-cornwall");
        return Task.FromResult<Action?>(null);
    }

    private static Task<Action?> OpenCards(TourContext c)
    {
        c.Services.Go.Cards();
        var money = c.Page<MoneyViewModel>(Desktop.Page.Money);
        return Task.FromResult<Action?>(() => money.IsCards = false);
    }

    private static async Task<Action?> OpenFriday(TourContext c)
    {
        var page = c.Page<ProjectsViewModel>(Desktop.Page.Home);
        if (!await c.WaitFor(() => page.Friday is not null) || page.Friday is not { } friday)
            return null;
        var lists = new[] { friday.Companies, friday.Chase };
        foreach (var list in lists.Where(l => !l.Open))
            list.ToggleCommand.Execute(null);
        return () =>
        {
            foreach (var list in lists.Where(l => l.Open))
                list.ToggleCommand.Execute(null);
        };
    }

    private static Task<Action?> SplitVoiceNote(TourContext c)
    {
        var page = c.Page<ProjectsViewModel>(Desktop.Page.Home);
        page.OpenVoiceNoteCommand.Execute(null);
        if (page.VoiceNote is { } note)
        {
            note.Words = TourScript.VoiceNote;
            note.MakeTasksCommand.Execute(null);
        }
        return Task.FromResult<Action?>(() => page.VoiceNote?.CloseCommand.Execute(null));
    }

    private static Task<Action?> OpenBoard(TourContext c)
    {
        c.Services.Go.Project("demo-proj-clickup");
        var projects = c.Page<ProjectsViewModel>(Desktop.Page.Projects);
        var wasBoard = projects.IsBoard;
        projects.BoardViewCommand.Execute(null);
        return Task.FromResult<Action?>(wasBoard ? null : () => projects.ListViewCommand.Execute(null));
    }
}
