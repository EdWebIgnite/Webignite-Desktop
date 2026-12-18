using Webignite.Core.Showcase;

namespace Webignite.Tests;

/// <summary>The demo walkthrough's script and the wording and timing rules its steps keep.</summary>
public sealed class ShowcaseTourTests
{
    private static readonly IReadOnlyList<TourStep> Steps = WalkthroughScript.Steps;

    [Fact]
    public void Every_step_says_something_and_shows_somewhere()
    {
        Assert.All(Steps, step =>
        {
            Assert.False(string.IsNullOrWhiteSpace(step.Section));
            if (step.IsCard)
            {
                Assert.False(string.IsNullOrWhiteSpace(step.Heading));
                Assert.Null(step.Page);
            }
            else
            {
                Assert.False(string.IsNullOrWhiteSpace(step.Caption));
                Assert.False(string.IsNullOrWhiteSpace(step.Page));
            }
        });
    }

    [Fact]
    public void It_opens_and_closes_on_a_title_card_and_each_section_starts_with_one()
    {
        Assert.True(Steps[0].IsCard);
        Assert.True(Steps[^1].IsCard);
        foreach (var section in Steps.Select(s => s.Section).Distinct().ToList())
            Assert.True(Steps.First(s => s.Section == section).IsCard, section + " starts without a title card");
        // A section's steps sit together, not scattered.
        Assert.Equal(Steps.Select(s => s.Section).Distinct().ToList().Count, Steps.Select((s, i) => i == 0 || Steps[i - 1].Section != s.Section).Count(b => b));
    }

    [Fact]
    public void Captions_have_no_american_spellings_or_em_dashes_and_are_short_enough_to_read()
    {
        Assert.All(Steps, step =>
        {
            var words = (step.Heading + " " + step.Caption).Trim();
            Assert.Empty(TourWording.Problems(words));
            // Three lines at most on screen: each step waits for Next, so there is time to read it.
            Assert.True(TourTiming.Words(step.Caption) <= 32, $"Too long: {step.Caption}");
        });
    }

    [Fact]
    public void The_wording_check_catches_american_spellings_and_em_dashes()
    {
        Assert.NotEmpty(TourWording.Problems("Pick a color"));
        Assert.NotEmpty(TourWording.Problems("We organize the inbox"));
        Assert.NotEmpty(TourWording.Problems("One — two"));
        Assert.Empty(TourWording.Problems("Pick a colour, organise the catalogue, check the diary"));
    }

    [Fact]
    public void Reading_time_is_150_words_a_minute_plus_a_second_and_never_under_3_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(3), TourTiming.Reading("Three short words"));
        Assert.Equal(TimeSpan.FromSeconds(9), TourTiming.Reading(string.Join(' ', Enumerable.Repeat("word", 20))));
        Assert.Equal(TourTiming.TitleCard, TourTiming.Hold(TourStep.Card("Mail", "Mail")));
    }

    [Fact]
    public void Targets_are_names_or_known_kinds()
    {
        string[] kinds = ["type:", "card:", "text:"];
        Assert.All(Steps.Where(s => s.Target is not null), step =>
            Assert.True(!step.Target!.Contains(':', StringComparison.Ordinal) || kinds.Any(k => step.Target.StartsWith(k, StringComparison.Ordinal)), step.Target));
    }

    [Fact]
    public void The_progress_line_names_the_section_and_the_step()
    {
        Assert.Equal($"Ignis · 1 of {Steps.Count}", WalkthroughScript.Progress(Steps, 0));
    }
}
