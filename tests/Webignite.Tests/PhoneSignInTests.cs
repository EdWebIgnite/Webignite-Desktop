using Webignite.Core.Phone;

namespace Webignite.Tests;

public sealed class PhoneSignInTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 9, 0, 0, TimeSpan.FromHours(2));

    private static readonly PhoneSignInHandover Handover =
        new("https://sync.webignite.example", "eddie@webignite.example", "one-time-token", Enumerable.Range(0, 32).Select(i => (byte)i).ToArray());

    [Fact]
    public void The_phone_opens_the_sign_in_with_the_code_until_it_runs_out()
    {
        var made = PhoneSignIn.Make(Handover, Now + PhoneSignIn.Lasts);
        Assert.True(PhoneSignIn.IsSignInCode(made.Payload));
        Assert.Matches("^[A-Z2-9]{4}-[A-Z2-9]{4}$", made.Code);
        Assert.DoesNotContain("one-time-token", made.Payload, StringComparison.Ordinal);

        var (signIn, problem) = PhoneSignIn.Open(made.Payload, made.Code.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal), Now.AddMinutes(9));
        Assert.Null(problem);
        Assert.Equal(Handover.ServerAddress, signIn!.ServerAddress);
        Assert.Equal(Handover.Email, signIn.Email);
        Assert.Equal(Handover.Token, signIn.Token);
        Assert.Equal(Handover.TransferKey, signIn.TransferKey);

        Assert.Contains("run out", PhoneSignIn.Open(made.Payload, made.Code, Now + PhoneSignIn.Lasts + TimeSpan.FromSeconds(1)).Problem);
        Assert.Contains("doesn't fit", PhoneSignIn.Open(made.Payload, "ABCD-EFGH", Now).Problem);
    }

    [Fact]
    public void The_personal_key_for_the_calendar_rides_in_the_same_code_and_an_older_code_has_none()
    {
        var personal = PersonalLock.NewKey();
        var made = PhoneSignIn.Make(Handover with { PersonalKey = personal }, Now + PhoneSignIn.Lasts);
        Assert.Equal(personal, PhoneSignIn.Open(made.Payload, made.Code, Now).SignIn!.PersonalKey);
        var older = PhoneSignIn.Make(Handover, Now + PhoneSignIn.Lasts);
        var (signIn, problem) = PhoneSignIn.Open(older.Payload, older.Code, Now);
        Assert.Null(problem);
        Assert.Null(signIn!.PersonalKey);
    }

    [Fact]
    public void A_mailbox_code_isnt_taken_for_a_sign_in_nor_the_other_way_round()
    {
        var signIn = PhoneSignIn.Make(Handover, Now + PhoneSignIn.Lasts);
        Assert.Contains("isn't a sign-in", PhoneSignIn.Open(Webignite.Core.Mail.MailboxTransfer.Prefix + signIn.Payload[PhoneSignIn.Prefix.Length..], signIn.Code, Now).Problem);
        Assert.Contains("isn't a mailbox", Webignite.Core.Mail.MailboxTransfer.Open(signIn.Payload, signIn.Code, Now, () => "x").Problem);
        Assert.Contains("didn't scan", PhoneSignIn.Open(PhoneSignIn.Prefix + "abc", signIn.Code, Now).Problem);
    }

    [Fact]
    public void The_lock_takes_any_spacing_of_the_code_and_refuses_a_short_one()
    {
        var (payload, code) = QrLock.Lock("TEST-1:", [1, 2, 3]);
        Assert.Equal([1, 2, 3], QrLock.Open("TEST-1:", payload, " " + code.Replace("-", "  ", StringComparison.Ordinal).ToLowerInvariant()).Plain);
        Assert.Equal(QrLock.Trouble.CodeLength, QrLock.Open("TEST-1:", payload, "ABC").Trouble);
        Assert.Equal(QrLock.Trouble.NotOurs, QrLock.Open("OTHER-1:", payload, code).Trouble);
    }
}
