using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Alerts;
using Webignite.Core.Calendar;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// My day's Your morning card: one line for each step of today's morning sweep (<see cref="MorningSweeper"/>), with
/// Undo for the sorting and the receipts kept, and a list behind each line, made only when opened: the mail gone quiet
/// with Draft a chase and Stop waiting, the diary problems with their fixes, the receipts to check with Use this and Not
/// this. Made only when the sweep ran today and has something to say; Dismiss hides it until tomorrow.
/// </summary>
public sealed partial class MorningCardPart : ObservableObject
{
    private readonly AppServices services;
    private MorningResult result;

    public MorningCardPart(AppServices services, MorningResult result)
    {
        this.services = services;
        this.result = result;
    }

    /// <summary>The card to show for today, or null so nothing is built: not run today, dismissed, or nothing to say.</summary>
    public static MorningCardPart? For(AppServices services)
    {
        var result = services.Settings.Morning;
        return result.Day == DateOnly.FromDateTime(DateTime.Today) && !result.Dismissed && MorningLines.HasAnything(result)
            ? new MorningCardPart(services, result) : null;
    }

    /// <summary>The result changed (a button here, or a fresh run): the lines are read again; open lists are made again.</summary>
    public void Reload(MorningResult changed)
    {
        result = changed;
        OnPropertyChanged(string.Empty);
        if (QuietOpen)
            FillQuiet();
        if (DiaryOpen)
            FillDiary();
        if (ReceiptsOpen)
            FillReceipts();
        if (TouchOpen)
            FillTouch();
        if (BriefsOpen)
            FillBriefs();
    }

    public string When => $"Swept at {result.At.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)}";

    public string? SortLine => MorningLines.Sorting(result, MailTriage.Groups(services));
    public bool HasSortLine => SortLine is not null;
    public bool CanUndoSort => !result.SortUndone && result.SortedMail.Count > 0;

    public string? QuietLine => MorningLines.Quiet(result);
    public bool HasQuietLine => QuietLine is not null;

    public string? DiaryLine => MorningLines.Diary(result);
    public bool HasDiaryLine => DiaryLine is not null;

    public string? ReceiptsLine => MorningLines.Receipts(result);
    public bool HasReceiptsLine => ReceiptsLine is not null;
    public bool CanUndoReceipts => !result.KeptUndone && result.Kept.Count > 0;
    public bool CanOpenReceipts => result.ToCheck.Count > 0 || (!result.KeptUndone && result.Kept.Count > 0);

    /// <summary>What the regular sweep found too (budgets, renewals, birthdays), short; all of it on Overview.</summary>
    public string SweepLine
    {
        get
        {
            var alerts = services.Settings.SweepFound.Alerts.Where(a => a.Kind is not (AlertKind.Diary or AlertKind.Receipt)).ToList();
            return alerts.Count == 0 ? ""
                : string.Join("; ", alerts.Take(3).Select(a => a.Title)) + (alerts.Count > 3 ? $"; and {alerts.Count - 3} more on Overview" : "");
        }
    }

    public bool HasSweepLine => SweepLine.Length > 0;

    public string ProblemLine => string.Join(" ", result.Problems);
    public bool HasProblems => result.Problems.Count > 0;

    [ObservableProperty] public partial string Message { get; set; } = "";

    [RelayCommand]
    private void Dismiss() => services.MorningSweep.Dismiss();

    [RelayCommand]
    private async Task UndoSort() => Message = await services.MorningSweep.UndoSortAsync() ?? "";

    [RelayCommand]
    private void UndoReceipts() => services.MorningSweep.UndoReceipts();

    [RelayCommand]
    private void OpenSweep() => services.Go.To(Page.Overview);

    // Briefs for the next working day's meetings

    public string? BriefsLine => MorningLines.Briefs(result);
    public bool HasBriefsLine => BriefsLine is not null;

    [ObservableProperty] public partial bool BriefsOpen { get; set; }
    public ObservableCollection<MorningBriefRow> BriefRows { get; } = [];

    [RelayCommand]
    private void ToggleBriefs()
    {
        BriefsOpen = !BriefsOpen;
        if (BriefsOpen)
            FillBriefs();
        else
            BriefRows.Clear();
    }

    private void FillBriefs()
    {
        BriefRows.Clear();
        foreach (var brief in result.Briefs)
            BriefRows.Add(new MorningBriefRow(brief, services));
    }

    // Gone quiet

    /// <summary>The groups this morning's sort put mail in, each opening Mail at that group.</summary>
    [ObservableProperty] public partial bool SortOpen { get; set; }
    public ObservableCollection<MorningGroupRow> SortRows { get; } = [];
    public bool CanOpenSort => !result.SortUndone && result.SortedCount > 0;

    [RelayCommand]
    private void ToggleSort()
    {
        SortOpen = !SortOpen;
        SortRows.Clear();
        if (!SortOpen)
            return;
        var groups = MailTriage.Groups(services);
        foreach (var group in result.Groups.Where(g => g.Count > 0))
            SortRows.Add(new MorningGroupRow(MorningLines.GroupWords(group.Keyword, group.Count, groups),
                groups.FirstOrDefault(g => g.Keyword == Webignite.Core.Mail.Triage.Normalize(group.Keyword))?.Colour ?? "grey",
                () => services.Go.MailGroup(group.Keyword)));
    }

    [ObservableProperty] public partial bool QuietOpen { get; set; }
    public ObservableCollection<MorningQuietRow> QuietRows { get; } = [];

    [RelayCommand]
    private void ToggleQuiet()
    {
        QuietOpen = !QuietOpen;
        if (QuietOpen)
            FillQuiet();
        else
            QuietRows.Clear();
    }

    private void FillQuiet()
    {
        QuietRows.Clear();
        foreach (var quiet in result.Quiet)
            QuietRows.Add(new MorningQuietRow(quiet, this));
    }

    internal void DraftChase(QuietMail quiet) => Message = services.MorningSweep.DraftChase(quiet) ?? "The chase is open in Mail. Nothing goes until you click Send.";

    internal void StopWaiting(QuietMail quiet) => services.MorningSweep.StopWaiting(quiet);

    // Diary

    [ObservableProperty] public partial bool DiaryOpen { get; set; }
    public ObservableCollection<MorningDiaryRow> DiaryRows { get; } = [];

    [RelayCommand]
    private void ToggleDiary()
    {
        DiaryOpen = !DiaryOpen;
        if (DiaryOpen)
            FillDiary();
        else
            DiaryRows.Clear();
    }

    private void FillDiary()
    {
        DiaryRows.Clear();
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var (problem, fix) in services.MorningSweep.DiaryFixes())
            DiaryRows.Add(new MorningDiaryRow(problem, fix, today, this));
    }

    internal async Task Fix(DiaryProblem problem, DiaryProposal fix) =>
        Message = await services.MorningSweep.FixAsync(problem, fix) ?? "";

    internal void OpenDay(DateOnly day) => services.Go.Diary(day);

    /// <summary>The shops as saved, read once for the card's lists, so a spend shows its shop's name and the bank's text.</summary>
    internal Webignite.Core.Finance.ShopSettings Shops => field ??= services.Settings.Shops;

    // Receipts

    [ObservableProperty] public partial bool ReceiptsOpen { get; set; }
    public ObservableCollection<MorningReceiptRow> ReceiptRows { get; } = [];

    [RelayCommand]
    private void ToggleReceipts()
    {
        ReceiptsOpen = !ReceiptsOpen;
        if (ReceiptsOpen)
            FillReceipts();
        else
            ReceiptRows.Clear();
    }

    private void FillReceipts()
    {
        ReceiptRows.Clear();
        if (!result.KeptUndone)
            foreach (var kept in result.Kept)
                ReceiptRows.Add(new MorningReceiptRow(kept, true, this));
        foreach (var check in result.ToCheck)
            ReceiptRows.Add(new MorningReceiptRow(check, false, this));
    }

    // Keep in touch

    public string? TouchLine => MorningLines.Touch(result);
    public bool HasTouchLine => TouchLine is not null;

    [ObservableProperty] public partial bool TouchOpen { get; set; }
    public ObservableCollection<MorningTouchRow> TouchRows { get; } = [];

    [RelayCommand]
    private void ToggleTouch()
    {
        TouchOpen = !TouchOpen;
        if (TouchOpen)
            FillTouch();
        else
            TouchRows.Clear();
    }

    private void FillTouch()
    {
        TouchRows.Clear();
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var touch in result.Touch)
            TouchRows.Add(new MorningTouchRow(touch, today, this));
    }

    internal void WriteTo(TouchPerson touch) => Message = services.MorningSweep.WriteTo(touch) ?? "The mail is open in Mail. Nothing goes until you click Send.";

    internal void SnoozeTouch(TouchPerson touch) => services.MorningSweep.SnoozeTouch(touch);

    internal void UseThis(ReceiptFound found) => services.MorningSweep.UseThis(found);

    internal void NotThis(ReceiptFound found) => services.MorningSweep.NotThis(found);
}

/// <summary>One group this morning's sort filled: "2 invoices and payments", its colour, and Open it in Mail.</summary>
public sealed partial class MorningGroupRow(string words, string colour, Action open)
{
    public string Words => words;
    public string Colour => colour;

    [RelayCommand]
    private void Open() => open();
}

/// <summary>A sent mail gone quiet: to whom, how long, and Draft a chase or Stop waiting.</summary>
public sealed partial class MorningQuietRow(QuietMail quiet, MorningCardPart card)
{
    public string Line => $"{quiet.To}, {Wording.Days(quiet.Days)}{(quiet.Nudged ? ", nudge asked for" : "")}";
    public string Subject => quiet.Subject.Length > 0 ? quiet.Subject : "(no subject)";

    [RelayCommand]
    private void DraftChase() => card.DraftChase(quiet);

    [RelayCommand]
    private void StopWaiting() => card.StopWaiting(quiet);
}

/// <summary>Someone to keep in touch with: who, when it last was, and Write a mail or Snooze 2 weeks.</summary>
public sealed partial class MorningTouchRow(TouchPerson touch, DateOnly today, MorningCardPart card)
{
    public string Name => touch.Name;
    public string Line => Webignite.Core.Clients.PeopleNotes.LastText(touch.Last, today);

    [RelayCommand]
    private void Write() => card.WriteTo(touch);

    [RelayCommand]
    private void Snooze() => card.SnoozeTouch(touch);
}

/// <summary>A diary problem: what and when, and the change that would fix it, or the diary at its day.</summary>
public sealed partial class MorningDiaryRow(DiaryProblem problem, DiaryProposal? fix, DateOnly today, MorningCardPart card)
{
    public string Day => Wording.Capital(Wording.Day(problem.Date, today)) + (Told is { } told ? $". The change: {fix!.Text}. {told}" : "");
    public string Text => problem.Text;
    public bool CanFix => fix is not null;
    public string FixTip => fix is null ? "" : fix.Text + (Told is { } told ? ". " + told : "");
    private string? Told => fix is null ? null : DiaryProposals.GuestsTold(fix.Before);

    [RelayCommand]
    private Task Fix() => fix is null ? Task.CompletedTask : card.Fix(problem, fix);

    [RelayCommand]
    private void Open() => card.OpenDay(problem.Date);
}

/// <summary>A receipt from mail: the spend, the mail it came in, why it matched, and Use this or Not this when not sure.</summary>
public sealed partial class MorningReceiptRow(ReceiptFound found, bool kept, MorningCardPart card)
{
    public string Spend => FridayCardPart.SpendLine(found.Party, found.Original, found.Amount, found.EntryDate, card.Shops);
    public string About => $"{found.FileName} from {found.From}. {found.Why}.";
    public bool Kept => kept;
    public bool ToCheck => !kept;

    [RelayCommand]
    private void UseThis() => card.UseThis(found);

    [RelayCommand]
    private void NotThis() => card.NotThis(found);
}

/// <summary>A meeting the morning has a brief ready for, with Open.</summary>
public sealed partial class MorningBriefRow(BriefMeeting brief, AppServices services)
{
    public string Time => brief.Start?.ToString("t", CultureInfo.CurrentCulture) ?? "All day";
    public string Title => brief.Title;

    [RelayCommand]
    private void Open() => services.Go.Brief(brief.EventId);
}
