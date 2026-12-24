using Avalonia.Threading;

namespace Webignite.Desktop;

/// <summary>
/// What runs on its own while the app is open, whichever pages are open or not: mail checks, payments from
/// Xero, website checks, syncing shared projects and the daily backup. One timer looks once a minute at what is due. The jobs
/// themselves are handed in, so they can tell whatever pages are open what changed.
/// </summary>
public sealed class BackgroundJobs(AppServices services) : IDisposable
{
    private readonly DispatcherTimer minute = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly DispatcherTimer assistants = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer chat = new() { Interval = Webignite.Core.Chat.ChatTiming.Lively };
    private Task? chatSync;
    private DateTimeOffset assistantsSeen;
    private DateTimeOffset lastBackupLook = DateTimeOffset.Now;
    private DateTimeOffset nextFileLook = DateTimeOffset.Now.AddMinutes(10);

    public Func<Task>? CheckMail { get; init; }
    public Func<Task>? CheckPayments { get; init; }
    public Func<Task>? CheckSites { get; init; }
    public Func<Task>? CheckXeroClients { get; init; }
    public Func<Task>? CheckXeroDocuments { get; init; }
    public Func<Task>? CheckXeroBills { get; init; }

    /// <summary>Syncs; run every minute while signed in to a sync server (chat and status each time, the rest every 15 minutes).</summary>
    public Func<Task>? SyncProjects { get; init; }

    /// <summary>
    /// Claude or ChatGPT changed something through the connector (another process, the same database): which
    /// areas, e.g. projects or todos. Looked for every few seconds; reading the note is one small query.
    /// </summary>
    public Action<IReadOnlyList<string>>? AssistantChanged { get; init; }

    /// <summary>Whether the chat window is open; while it is (or messages went lately), chat is looked for every few seconds.</summary>
    public Func<bool>? ChatOpen { get; init; }

    /// <summary>Runs once a minute after the jobs, for small housekeeping such as letting unused pages go.</summary>
    public Action? EveryMinute { get; init; }

    /// <summary>When mail was last checked, by the timer or by hand.</summary>
    public DateTimeOffset LastMailCheck { get; set; } = DateTimeOffset.MinValue;

    /// <summary>Starts the timer, backs up if due and checks mail straight away.</summary>
    public void Start()
    {
        services.BackUpAsync().Forget("Backing up");
        if (CheckMail is not null)
            CheckMail().Forget("Checking mail");
        minute.Tick += Tick;
        minute.Start();
        if (SyncProjects is not null)
        {
            chat.Tick += ChatTick;
            chat.Start();
        }
        if (AssistantChanged is not null)
        {
            assistantsSeen = ReadSignal()?.At ?? DateTimeOffset.MinValue;
            assistants.Tick += AssistantsTick;
            assistants.Start();
        }
    }

    private void AssistantsTick(object? sender, EventArgs e) => LookForAssistants();

    // From the moment the app is open the chat listens as if its window were open: while the person is at the PC, a
    // quick sync every few seconds brings messages in almost at once and keeps them showing as online. One at a
    // time: a sync still running is left to finish. With the server out of reach it waits for the minute's sync.
    private void ChatTick(object? sender, EventArgs e)
    {
        if (chatSync is { IsCompleted: false } || !services.MaySync
            || !Webignite.Core.Chat.ChatTiming.IsLively(ChatOpen?.Invoke() == true, services.Chat.LastMessageAt, IdleClock.LastActive(), DateTimeOffset.UtcNow,
                reachable: !services.SyncInTrouble))
            return;
        chatSync = SyncProjects!();
        chatSync.Forget("Looking for chat messages");
    }

    /// <summary>What the timer does every few seconds: if Claude or ChatGPT changed something since, says which parts.</summary>
    public void LookForAssistants()
    {
        if (ReadSignal() is not { } mark || mark.At <= assistantsSeen)
            return;
        var areas = mark.Since(assistantsSeen);
        assistantsSeen = mark.At;
        if (areas.Count > 0)
            AssistantChanged?.Invoke(areas);
    }

    // The connector may be writing at the same moment; a failed read is simply tried again next time.
    private Webignite.Data.AssistantSignal.Mark? ReadSignal()
    {
        try
        {
            return Webignite.Data.AssistantSignal.Read(services.Store);
        }
        catch (Exception problem) when (problem is Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException)
        {
            Webignite.Data.AppLog.Write("Looking for changes from Claude or ChatGPT", problem);
            return null;
        }
    }

    private void Tick(object? sender, EventArgs e)
    {
        var now = DateTimeOffset.Now;
        Each("Catching up after midnight", services.CatchUp); // a moment's work only after midnight; otherwise it returns at once
        // Mail is checked every few minutes (Settings), even when another page is open.
        Each("Checking mail", () =>
        {
            if (CheckMail is not null && now - LastMailCheck >= Webignite.Core.Mail.NewMail.Interval(services.Settings.MailCheck))
                CheckMail().Forget("Checking mail");
        });
        // Every few hours: who has answered, or was mailed, in mail not kept on this PC.
        Each("Asking the mail servers who has answered", () => services.MailBeyond.Tick(now));
        // Payments are read from Xero every half hour.
        Each("Checking Xero for payments", () =>
        {
            if (CheckPayments is not null && services.XeroApi is not null && services.Payments.Due(now))
                CheckPayments().Forget("Checking Xero for payments");
        });
        // Xero's customers come in as clients every few hours, and on the first minute after start.
        Each("Bringing clients in from Xero", () =>
        {
            if (CheckXeroClients is not null && services.XeroApi is not null && services.XeroClients.Due(now))
                CheckXeroClients().Forget("Bringing clients in from Xero");
        });
        // Quotes and invoices made in Xero itself come in every few hours, and on the first minute after start.
        Each("Bringing in quotes and invoices from Xero", () =>
        {
            if (CheckXeroDocuments is not null && services.XeroApi is not null && services.XeroDocuments.Due(now))
                CheckXeroDocuments().Forget("Bringing in quotes and invoices from Xero");
        });
        // Bills still to pay are read from Xero every few hours too.
        Each("Reading bills from Xero", () =>
        {
            if (CheckXeroBills is not null && services.XeroApi is not null && services.XeroBills.Due(now))
                CheckXeroBills().Forget("Reading bills from Xero");
        });
        // Quotes and invoices made final with no signal get their number, and go, once the sync server answers.
        Each("Sending what waited for signal", () =>
        {
            if (services.Signal.Any())
                services.Signal.RunAsync().Forget("Sending what waited for signal");
        });
        // Client websites are visited every 15 minutes.
        Each("Checking client websites", () =>
        {
            if (CheckSites is not null && services.SiteWatch.Due(now))
                CheckSites().Forget("Checking client websites");
        });
        // Chat and your status sync every minute while signed in, the rest every 15 minutes; a sync still running is left to finish.
        Each("Syncing shared projects", () =>
        {
            if (SyncProjects is not null && services.MaySync)
                SyncProjects().Forget("Syncing shared projects");
        });
        // Once a day, and not in the first minutes: files of tasks deleted over 30 days ago go off this PC, and what
        // was kept in the temporary folder for an Undo.
        if (now >= nextFileLook)
        {
            nextFileLook = now.AddDays(1);
            Task.Run(services.Projects.ClearDeletedFiles).Forget("Clearing the files of deleted tasks");
            Task.Run(() => Webignite.Services.TemporaryFiles.Clear(Path.GetTempPath(), DateTime.UtcNow)).Forget("Clearing old temporary files");
        }
        // Once an hour, whether the daily backup is due, for when the app stays open for days.
        if (now - lastBackupLook >= TimeSpan.FromHours(1))
        {
            lastBackupLook = now;
            Each("Backing up", () => services.BackUpAsync().Forget("Backing up"));
            // And repeating tasks ticked off earlier come back onto the lists when their day arrives.
            Each("Bringing back repeating tasks", () => services.Projects.BringBackRepeating());
        }
        // The diaries given a Google calendar are read every 15 minutes.
        Each("Reading the Google diaries", () => services.GoogleDiaries.Tick(now));
        // The sweep: at the times chosen, and a look for anything urgent every few minutes.
        Each("Sweeping for what needs doing", () => services.Sweep.Tick(now));
        // The morning sweep, once a day at its time (or the first minute after it that the app is open).
        Each("Starting the morning sweep", () => services.MorningSweep.Tick(now));
        // The Friday reconcile, once a week at its day and time (or the first start after it that day or the next working day).
        Each("Starting the Friday reconcile", () => services.FridayReconcile.Tick(now));
        // The month-end, once a month on its day (or the first start after it that month), for the month just ended.
        Each("Starting the month-end", () => services.MonthEnd.Tick(now));
        // Lists kept unlocked for quick reading are let go once nothing has asked for them for a few minutes.
        Each("Letting go of lists nobody uses", () => services.Store.LetGoOfUnused(TimeSpan.FromMinutes(3)));
        Each("The minute's housekeeping", () => EveryMinute?.Invoke());
    }

    /// <summary>One job of the round: what goes wrong in it is logged, and the rest of the round still runs.</summary>
    internal static void Each(string what, Action job)
    {
        try
        {
            job();
        }
        catch (Exception problem) when (problem is not OutOfMemoryException)
        {
            Webignite.Data.AppLog.Write(what, problem);
        }
    }

    public void Dispose()
    {
        minute.Stop();
        minute.Tick -= Tick;
        assistants.Stop();
        assistants.Tick -= AssistantsTick;
        chat.Stop();
        chat.Tick -= ChatTick;
    }
}
