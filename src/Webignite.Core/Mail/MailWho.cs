namespace Webignite.Core.Mail;

/// <summary>
/// Who a mail's heading names. Usually the sender; on a mail sent from one of the person's own mailboxes, the first
/// person it went to who isn't them, so a sent mail to Trimax says "To Leon" and opens Trimax, not the person
/// themselves twice.
/// </summary>
public static class MailWho
{
    /// <param name="Person">Who to name, or null when nobody is known.</param>
    /// <param name="Sent">Whether the mail was sent from one of the person's own mailboxes.</param>
    /// <param name="Others">On a sent mail, how many more people it went to (To and Cc).</param>
    public sealed record Who(MailPerson? Person, bool Sent, int Others)
    {
        /// <summary>"Leon", "To Leon" or "To Leon and 2 more"; "To nobody yet" for a draft nobody is on.</summary>
        public string Name
        {
            get
            {
                var name = Person is null ? "" : Person.Display;
                if (!Sent)
                    return name;
                if (Person is null)
                    return "To nobody yet";
                return Others == 0 ? $"To {name}" : $"To {name} and {Others} more";
            }
        }
    }

    /// <summary>
    /// Who a list of Sent or Drafts names a mail by: the people it goes to (To, then Cc), each once. Every mail there is
    /// from the person themselves, so naming the sender would say the same on every row.
    /// </summary>
    public static Who Outgoing(MailSummary mail)
    {
        ArgumentNullException.ThrowIfNull(mail);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var people = mail.To.Concat(mail.Cc).Where(p => seen.Add(p.Address.Trim())).ToList();
        return people.Count == 0 ? new Who(null, true, 0) : new Who(people[0], true, people.Count - 1);
    }

    public static Who For(MailSummary mail, IReadOnlyCollection<string> myAddresses)
    {
        bool Mine(string? address) => address is not null && myAddresses.Contains(address.Trim(), StringComparer.OrdinalIgnoreCase);
        if (!Mine(mail.From?.Address))
            return new Who(mail.From, false, 0);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var others = mail.To.Concat(mail.Cc).Where(p => !Mine(p.Address) && seen.Add(p.Address.Trim())).ToList();
        // A mail to oneself names oneself.
        return others.Count == 0 ? new Who(mail.From, false, 0) : new Who(others[0], true, others.Count - 1);
    }
}
