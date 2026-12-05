using Webignite.Core.Accounts;

namespace Webignite.Tests;

/// <summary>The setup guide's steps: where it starts, moving through, and what the main button says.</summary>
public sealed class SetupGuideTests
{
    private static readonly IReadOnlyList<SetupStep> Steps = SetupGuide.Steps(xero: true);

    [Fact]
    public void It_starts_on_joining_unless_this_pc_is_signed_in_then_on_xero()
    {
        Assert.Equal("join", Steps[SetupGuide.Start(signedIn: false)].Key);
        Assert.Equal("xero", Steps[SetupGuide.Start(signedIn: true)].Key);
    }

    [Fact]
    public void Joining_xero_and_chatgpt_come_first_on_settings_then_a_look_round_and_done_last()
    {
        Assert.Equal(["join", "xero", "chatgpt"], Steps.Take(3).Select(s => s.Key));
        Assert.All(Steps.Take(3), s => Assert.True(s.Page == "Settings" && s.Section is not null && s.Check != SetupCheck.None && s.DoneText.Length > 0));
        Assert.All(Steps.Skip(3), s => Assert.Equal(SetupCheck.None, s.Check));
        Assert.Equal("done", Steps[^1].Key);
        Assert.Equal(Steps.Count, Steps.Select(s => s.Key).Distinct().Count());
    }

    [Fact]
    public void Without_xero_there_is_no_xero_step_and_quotes_and_invoices_say_nothing_of_it()
    {
        var steps = SetupGuide.Steps(xero: false);

        Assert.Equal(["join", "chatgpt"], steps.Take(2).Select(s => s.Key));
        Assert.Equal("chatgpt", steps[SetupGuide.Start(signedIn: true)].Key);
        Assert.Equal(Steps.Count - 1, steps.Count);
        Assert.All(steps, s => Assert.DoesNotContain("Xero", s.Title + s.Text + s.DoneText, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Back_and_next_stay_within_the_steps_and_the_button_says_what_happens()
    {
        Assert.Equal(0, SetupGuide.Back(0));
        Assert.Equal(Steps.Count - 1, SetupGuide.Next(Steps, Steps.Count - 1));
        Assert.Equal("Skip for now", SetupGuide.NextLabel(Steps, 0, done: false));
        Assert.Equal("Next", SetupGuide.NextLabel(Steps, 0, done: true));
        Assert.Equal("Next", SetupGuide.NextLabel(Steps, 4, done: false));
        Assert.Equal("Finish", SetupGuide.NextLabel(Steps, Steps.Count - 1, done: true));
        Assert.Equal($"Step 2 of {Steps.Count}", SetupGuide.Progress(Steps, 1));
    }

    [Fact]
    public void The_words_are_plain_without_long_dashes()
    {
        Assert.All(Steps.Concat(SetupGuide.Steps(xero: false)), s => Assert.DoesNotContain('—', s.Title + s.Text + s.DoneText));
    }
}
