namespace Webignite.Core.Mail;

/// <summary>The order a list of mail is shown in.</summary>
public enum MailOrder
{
    Newest,
    Oldest,
    UnreadFirst,
    Sender,
}

public static class MailOrders
{
    public static string Label(MailOrder order) => order switch
    {
        MailOrder.Oldest => "Oldest first",
        MailOrder.UnreadFirst => "Unread first",
        MailOrder.Sender => "By sender",
        _ => "Newest first",
    };

    /// <summary>
    /// Conversations in the order asked for, each by when its newest mail arrived (<paramref name="arrived"/>, so one
    /// that was snoozed counts from when it came back). Unread first and by sender are newest first within.
    /// </summary>
    public static IReadOnlyList<MailThread> Sort(IEnumerable<MailThread> threads, MailOrder order, Func<MailSummary, DateTimeOffset> arrived)
    {
        ArgumentNullException.ThrowIfNull(threads);
        ArgumentNullException.ThrowIfNull(arrived);
        var newest = threads.OrderByDescending(t => arrived(t.Latest));
        return order switch
        {
            MailOrder.Oldest => [.. threads.OrderBy(t => arrived(t.Latest))],
            MailOrder.UnreadFirst => [.. threads.OrderByDescending(t => t.AnyUnread).ThenByDescending(t => arrived(t.Latest))],
            // As the list names them: the name, or the address of someone who gave none. In the phone's own language.
            MailOrder.Sender => [.. threads.OrderBy(t => SenderOf(t.Latest), StringComparer.CurrentCultureIgnoreCase).ThenByDescending(t => arrived(t.Latest))],
            _ => [.. newest],
        };
    }

    private static string SenderOf(MailSummary mail) =>
        mail.From is not { } from ? "" : string.IsNullOrWhiteSpace(from.Name) ? from.Address : from.Name.Trim();
}
