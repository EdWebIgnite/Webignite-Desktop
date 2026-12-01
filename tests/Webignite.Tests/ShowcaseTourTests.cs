using Webignite.Core.Showcase;

namespace Webignite.Tests;

/// <summary>The showcase tour's script: short, plain British English, every step with something to say.</summary>
public sealed class ShowcaseTourTests
{
    private static readonly IReadOnlyList<TourStep> Steps = TourScript.Steps;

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
        foreach (var section in TourScript.Sections)
            Assert.True(Steps.First(s => s.Section == section).IsCard, section + " starts without a title card");
        // A section's steps sit together, not scattered.
        Assert.Equal(TourScript.Sections.Count, Steps.Select((s, i) => i == 0 || Steps[i - 1].Section != s.Section).Count(b => b));
    }

    [Fact]
    public void Captions_are_british_with_no_em_dashes_and_short_enough_to_read()
    {
        Assert.All(Steps, step =>
        {
            var words = (step.Heading + " " + step.Caption).Trim();
            Assert.Empty(TourWording.Problems(words));
            // Two lines at most on screen.
            Assert.True(TourTiming.Words(step.Caption) <= 22, $"Too long: {step.Caption}");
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
    public void The_whole_tour_is_about_three_to_four_minutes_and_never_over_five()
    {
        var total = TourTiming.Total(Steps);
        Assert.InRange(total, TimeSpan.FromMinutes(2.5), TimeSpan.FromMinutes(4));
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
        Assert.Equal($"Webignite · 1 of {Steps.Count}", TourScript.Progress(Steps, 0));
    }
}
