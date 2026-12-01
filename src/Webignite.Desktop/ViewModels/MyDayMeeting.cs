using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;

namespace Webignite.Desktop.ViewModels;

/// <summary>A meeting on My day: when, what, where, and Join when it is held online.</summary>
public sealed partial class MyDayMeeting(CalendarEvent meeting, string problems = "", string? hint = null, Avalonia.Media.IBrush? colour = null)
{
    /// <summary>The bar beside it, in its diary's, person's or kind's colour as the calendar's chips are; null shows none.</summary>
    public Avalonia.Media.IBrush? Colour { get; } = colour;

    /// <summary>Notes on someone at the meeting ("Notes on Sam: Takes coffee black"), or null, so nothing is built for it.</summary>
    public string? Hint { get; } = hint;

    /// <summary>What the diary checks find wrong with it (a clash, no link, no agenda), or empty.</summary>
    public string Problems { get; } = problems;
    public bool HasProblems => Problems.Length > 0;

    public string Time => meeting.Start is { } start
        ? start.ToString("t", System.Globalization.CultureInfo.CurrentCulture)
        : "All day";

    public string Title => meeting.Title;

    /// <summary>The day it is on, for the diary to open at.</summary>
    public DateOnly Day => meeting.Date;
    public string Where => meeting.Location ?? "";
    public bool HasWhere => !string.IsNullOrWhiteSpace(meeting.Location);
    public bool CanJoin => meeting.JoinLink is { Length: > 0 };

    [RelayCommand]
    private Task Join() =>
        Uri.TryCreate(meeting.JoinLink, UriKind.Absolute, out var link) ? AppServices.OpenInBrowser(link) : Task.CompletedTask;
}
