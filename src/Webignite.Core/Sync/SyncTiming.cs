namespace Webignite.Core.Sync;

/// <summary>
/// How often sync runs. Every minute it takes in what your partner sent and sends chat and your status, so messages
/// stay quick; everything else goes every 15 minutes, when you click Sync now, as Webignite closes, and a few seconds
/// after a task, project, quote, invoice, client, contact, spend, bill or retainer changes here.
/// </summary>
public static class SyncTiming
{
    public static readonly TimeSpan FullEvery = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How long after something shared changes here it is sent, so your partner has it in moments rather than at the
    /// next 15 minutes. Changes made close together (typing a few tasks in a row) wait for the last and go as one.
    /// </summary>
    public static readonly TimeSpan SendAfter = TimeSpan.FromSeconds(3);

    /// <summary>Whether this sync should send everything: the first one after starting, then every 15 minutes.</summary>
    public static bool FullDue(DateTimeOffset? lastFull, DateTimeOffset now) => lastFull is not { } last || now - last >= FullEvery;
}
