namespace Webignite.Core.Mail;

/// <summary>
/// A mailbox whose server refused the password. Trying it again every few minutes gets the PC blocked by some hosts, so it
/// waits longer each time, until the password or the sign-in is changed.
/// </summary>
public static class RefusedSignIn
{
    /// <summary>A quarter of an hour after the first refusal, doubling each time, never more than 4 hours.</summary>
    public static TimeSpan WaitAfter(int refusals) => TimeSpan.FromMinutes(Math.Min(240, 15 * Math.Pow(2, Math.Clamp(refusals - 1, 0, 10))));

    /// <summary>What is said while it waits.</summary>
    public static string Message(DateTimeOffset until) =>
        $"The mail server didn't accept the password. Ignis tries again at {until.ToLocalTime():t}. To try now, type the password again in the mailbox's settings.";
}
