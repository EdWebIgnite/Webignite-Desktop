namespace Webignite.Core.Mail;

/// <summary>The working day Find a time offers free times in.</summary>
public static class MeetingRequests
{
    /// <summary>The working day free times are offered in, in the diaries' time.</summary>
    public static readonly TimeOnly DayStarts = new(9, 0), DayEnds = new(17, 30);
}
