using Webignite.Core.Mail;

namespace Webignite.Phone;

/// <summary>One mail, wherever it's shown: the mailbox, the folder and its number there.</summary>
public readonly record struct MailKey(string AccountId, string Folder, uint Uid)
{
    public static MailKey Of(MailSummary mail) => new(mail.AccountId, mail.Folder, mail.Uid);
}

/// <summary>
/// What the person has just done to mail that the mail server hasn't answered to yet. The lists show it as done from
/// the first moment (an archived mail is gone, an opened one is read), and go back to what is stored if the server
/// says no. Used from the screen and from the background, so it is locked.
/// </summary>
public sealed class MailPending
{
    private readonly Lock gate = new();
    private readonly Dictionary<MailKey, int> leaving = [];
    private readonly List<Mark> marks = [];

    private sealed record Mark(MailKey Mail, bool? Seen, bool? Flagged);

    /// <summary>The mail is on its way to another folder: off the lists until the hold is let go.</summary>
    public IDisposable Leave(MailSummary mail)
    {
        var key = MailKey.Of(mail);
        lock (gate)
            leaving[key] = leaving.GetValueOrDefault(key) + 1;
        return new Hold(() =>
        {
            lock (gate)
            {
                if (leaving[key] == 1)
                    leaving.Remove(key);
                else
                    leaving[key]--;
            }
        });
    }

    /// <summary>The mail is being marked read, unread, flagged or not: shown so until the hold is let go. The newest mark counts.</summary>
    public IDisposable Set(MailSummary mail, bool? seen = null, bool? flagged = null)
    {
        var mark = new Mark(MailKey.Of(mail), seen, flagged);
        lock (gate)
            marks.Add(mark);
        return new Hold(() =>
        {
            lock (gate)
                marks.RemoveAll(m => ReferenceEquals(m, mark));
        });
    }

    /// <summary>The mail as the person should see it now, or null when it's leaving.</summary>
    public MailSummary? Now(MailSummary mail)
    {
        lock (gate)
        {
            if (leaving.Count == 0 && marks.Count == 0)
                return mail;
            var key = MailKey.Of(mail);
            if (leaving.ContainsKey(key))
                return null;
            foreach (var mark in marks.Where(m => m.Mail == key))
                mail = mail with { Seen = mark.Seen ?? mail.Seen, Flagged = mark.Flagged ?? mail.Flagged };
            return mail;
        }
    }

    private sealed class Hold(Action letGo) : IDisposable
    {
        private Action? letGo = letGo;

        public void Dispose() => Interlocked.Exchange(ref letGo, null)?.Invoke();
    }
}
