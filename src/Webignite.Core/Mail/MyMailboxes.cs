using System.Text.Json;
using Webignite.Core.Phone;

namespace Webignite.Core.Mail;

/// <summary>One mailbox as my PC sends it to my phone: its settings and, when the PC has it, its password.</summary>
public sealed record MailboxFromPc
{
    public required string DisplayName { get; init; }
    public required string Address { get; init; }
    public required string ImapHost { get; init; }
    public int ImapPort { get; init; } = 993;
    public required string SmtpHost { get; init; }
    public int SmtpPort { get; init; } = 465;
    public string? UserName { get; init; }
    public string? SmtpUserName { get; init; }

    /// <summary>As <see cref="MailAccount.SignInWith"/>: the password is then the token of that sign-in.</summary>
    public string? SignInWith { get; init; }
    public string? Signature { get; init; }

    /// <summary>Quotes and invoices go out from this one.</summary>
    public bool SendsInvoices { get; init; }

    /// <summary>Null when the PC has no password saved for it: the phone keeps the one it has, and can't add it without one.</summary>
    public string? Password { get; init; }
}

/// <summary>
/// My mailboxes for my phone, as one record for each person: locked with the workspace key like every record and,
/// inside that, with the personal key only my PC and my phones hold (<see cref="PersonalLock"/>), so the sync server
/// and my partner's PC can't read the passwords. The PC sends it once a phone was signed in from it, with my tasks and
/// calendar; PCs never take it in.
/// </summary>
public sealed record MyMailboxesCopy(string Of, string Locked);

/// <summary>What the phone does to match its mailboxes to the PC's.</summary>
public sealed record MailboxChanges(
    IReadOnlyList<MailboxFromPc> Add,
    IReadOnlyList<(MailAccount Account, string? Password)> Change,
    IReadOnlyList<MailAccount> Remove)
{
    public bool None => Add.Count == 0 && Change.Count == 0 && Remove.Count == 0;
}

public static class MyMailboxes
{
    /// <summary>A signature longer than this is left off, as with the QR code; the picture always stays on the PC.</summary>
    public const int LongestSignature = 4000;

    private static readonly JsonSerializerOptions Json = new();

    /// <summary>The copy for this person, in a steady order so the same mailboxes make the same record.</summary>
    public static MyMailboxesCopy Make(string meId, IEnumerable<(MailAccount Account, string? Password)> mailboxes, byte[] personalKey)
    {
        var list = mailboxes
            .OrderBy(m => m.Account.Address, StringComparer.OrdinalIgnoreCase)
            .Select(m => new MailboxFromPc
            {
                DisplayName = m.Account.DisplayName,
                Address = m.Account.Address,
                ImapHost = m.Account.ImapHost,
                ImapPort = m.Account.ImapPort,
                SmtpHost = m.Account.SmtpHost,
                SmtpPort = m.Account.SmtpPort,
                UserName = m.Account.UserName,
                SmtpUserName = m.Account.SmtpUserName,
                SignInWith = m.Account.SignInWith,
                Signature = m.Account.Signature is { Length: <= LongestSignature } s ? s : null,
                SendsInvoices = m.Account.SendsInvoices,
                Password = string.IsNullOrEmpty(m.Password) ? null : m.Password,
            }).ToList();
        return new MyMailboxesCopy(meId, PersonalLock.Seal(JsonSerializer.Serialize(list, Json), personalKey));
    }

    /// <summary>The mailboxes again with the phone's personal key; null when it can't open them (a key from another PC).</summary>
    public static IReadOnlyList<MailboxFromPc>? Open(MyMailboxesCopy copy, byte[]? personalKey)
    {
        ArgumentNullException.ThrowIfNull(copy);
        if (PersonalLock.Open(copy.Locked, personalKey) is not { } text)
            return null;
        try
        {
            return JsonSerializer.Deserialize<List<MailboxFromPc>>(text, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Matches the phone to the PC by address. A mailbox the PC has and the phone doesn't is added, when the PC sent
    /// its password. One both have takes the PC's settings and password where they differ. One the PC sent before
    /// (<paramref name="cameBefore"/>) and no longer has is removed; one put on the phone some other way stays. What was
    /// done on the phone stands: one taken off there (<paramref name="takenOff"/>) doesn't come back, and a signature
    /// written there (<paramref name="ownSignature"/>) is kept.
    /// </summary>
    public static MailboxChanges Plan(
        IReadOnlyList<MailAccount> onPhone, Func<MailAccount, string?> passwordOnPhone,
        IReadOnlyList<MailboxFromPc> fromPc, IEnumerable<string> cameBefore,
        IEnumerable<string>? takenOff = null, IEnumerable<string>? ownSignature = null)
    {
        ArgumentNullException.ThrowIfNull(onPhone);
        ArgumentNullException.ThrowIfNull(passwordOnPhone);
        ArgumentNullException.ThrowIfNull(fromPc);
        var phone = onPhone.GroupBy(a => a.Address, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var pc = fromPc.GroupBy(m => m.Address, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        var off = (takenOff ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var signed = (ownSignature ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var add = new List<MailboxFromPc>();
        var change = new List<(MailAccount, string?)>();
        foreach (var mailbox in pc)
        {
            if (!phone.TryGetValue(mailbox.Address, out var account))
            {
                if (mailbox.Password is not null && !off.Contains(mailbox.Address))
                    add.Add(mailbox);
                continue;
            }
            var updated = account with
            {
                DisplayName = mailbox.DisplayName,
                ImapHost = mailbox.ImapHost,
                ImapPort = mailbox.ImapPort,
                SmtpHost = mailbox.SmtpHost,
                SmtpPort = mailbox.SmtpPort,
                UserName = mailbox.UserName,
                SmtpUserName = mailbox.SmtpUserName,
                SignInWith = mailbox.SignInWith,
                Signature = signed.Contains(mailbox.Address) ? account.Signature : mailbox.Signature ?? account.Signature,
                SendsInvoices = mailbox.SendsInvoices,
            };
            var password = mailbox.Password is { } p && p != passwordOnPhone(account) ? p : null;
            if (updated != account || password is not null)
                change.Add((updated, password));
        }
        var stillThere = pc.Select(m => m.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var remove = cameBefore.Where(a => !stillThere.Contains(a))
            .Select(a => phone.GetValueOrDefault(a)).OfType<MailAccount>().ToList();
        return new MailboxChanges(add, change, remove);
    }

    /// <summary>A mailbox from the PC as the phone keeps it, under the phone's own id.</summary>
    public static MailAccount ToAccount(MailboxFromPc mailbox, string id, DateTimeOffset created)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        return new MailAccount
        {
            Id = id,
            DisplayName = mailbox.DisplayName,
            Address = mailbox.Address,
            ImapHost = mailbox.ImapHost,
            ImapPort = mailbox.ImapPort,
            SmtpHost = mailbox.SmtpHost,
            SmtpPort = mailbox.SmtpPort,
            UserName = mailbox.UserName,
            SmtpUserName = mailbox.SmtpUserName,
            SignInWith = mailbox.SignInWith,
            Signature = mailbox.Signature,
            SendsInvoices = mailbox.SendsInvoices,
            Created = created,
        };
    }
}
