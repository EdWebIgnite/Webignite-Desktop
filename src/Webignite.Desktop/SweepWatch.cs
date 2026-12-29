using Webignite.Core.Alerts;

namespace Webignite.Desktop;

/// <summary>
/// Runs the sweep (<see cref="Sweeps"/>): every few minutes it looks for something urgent, such as a clash today, and
/// tells it at once; at the times chosen in Settings it tells everything not yet told. Notes go in the corner and, when
/// Webignite is behind, as a Windows notification; outside the working day it keeps quiet. What it found is kept
/// (setting <c>sweep</c>) for Overview and My day. Runs from <see cref="BackgroundJobs"/>, with no page open.
/// </summary>
public sealed class SweepWatch(AppServices services)
{
    /// <summary>How often it looks for something urgent between sweeps.</summary>
    public static readonly TimeSpan UrgentEvery = TimeSpan.FromMinutes(5);

    private DateTimeOffset lastLook = DateTimeOffset.MinValue;

    /// <summary>Something new was found or told: Overview and My day show it again.</summary>
    public event Action? Changed;

    /// <summary>The minute's look: a sweep when one is due, else an urgent check every few minutes.</summary>
    public void Tick(DateTimeOffset now)
    {
        var settings = services.Settings.Sweep;
        if (!settings.On)
            return;
        var sweeping = Sweeps.Due(settings, services.Settings.SweepFound.At is { Ticks: > 0 } at ? at : null, now);
        if ((!sweeping && now - lastLook < UrgentEvery) || looking is { IsCompleted: false })
            return;
        lastLook = now;
        looking = LookAsync(now, sweeping);
        looking.Forget("Sweeping for what needs doing");
    }

    private Task? looking;

    // Every document, task and entry is read for it, so off the screen's thread; what it found is told back on it.
    private async Task LookAsync(DateTimeOffset now, bool sweeping)
    {
        var found = await Task.Run(() => Sweeps.Check(Facts(now), now));
        Tell(found, now, sweeping, tellEvenIfQuiet: false);
    }

    /// <summary>Sweeps now, as Sweep now in Settings does, and returns what it found.</summary>
    public IReadOnlyList<SweepAlert> Run(DateTimeOffset now, bool sweeping = true, bool tellEvenIfQuiet = false)
    {
        lastLook = now;
        return Tell(Sweeps.Check(Facts(now), now), now, sweeping, tellEvenIfQuiet);
    }

    private IReadOnlyList<SweepAlert> Tell(IReadOnlyList<SweepAlert> found, DateTimeOffset now, bool sweeping, bool tellEvenIfQuiet)
    {
        var before = services.Settings.SweepFound;
        var quiet = !tellEvenIfQuiet && Sweeps.IsQuiet(services.Settings.Sweep, services.Settings.Diaries, now);
        var tell = Sweeps.ToTell(found, before.Told, sweeping, quiet);
        if (tell.Count > 0)
        {
            var (title, text) = Sweeps.Note(tell);
            services.Notify(title, text, () => services.Go.To(Page.Overview));
        }
        services.Settings.SweepFound = new SweepResult
        {
            At = sweeping ? now : before.At,
            Alerts = found,
            Told = Sweeps.Remember(found, before.Told, tell),
        };
        if (tell.Count > 0 || sweeping || !found.SequenceEqual(before.Alerts))
            Changed?.Invoke();
        return found;
    }

    private SweepFacts Facts(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        return new SweepFacts
        {
            Events = services.Store.ListEvents(today, today.AddDays(Sweeps.DiaryDays)),
            Diaries = services.Settings.Diaries,
            Entries = services.Store.ListEntries(today.AddDays(-Webignite.Core.Overview.AssistantCards.ReceiptDays), today),
            Documents = services.Documents.List(),
            Tasks = [.. services.Projects.EveryTask()],
            Cards = services.Settings.Cards,
            Companies = services.Settings.Companies,
            Shops = services.Settings.Shops,
            Contacts = services.Store.ListContacts(),
            Renewals = services.Store.ListRenewals(),
            People = services.Team().People,
            Zones = AttendeeZones.Of(services),
        };
    }
}
