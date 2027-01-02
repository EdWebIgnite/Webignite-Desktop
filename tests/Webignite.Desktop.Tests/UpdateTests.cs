using Webignite.Desktop;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>One restart always ends on the newest version.</summary>
public class UpdateTests
{
    private sealed class Feed : IUpdateFeed
    {
        public string? Newest { get; set; }
        public Exception? Fails { get; set; }
        public TaskCompletionSource? Slow { get; set; }
        public int Looks { get; private set; }
        public string? Downloaded { get; private set; }
        public string? Installed { get; private set; }

        public bool IsInstalled { get; init; } = true;
        public string Version => "0.2.465";

        public async Task<string?> GetNewestAsync(CancellationToken cancel)
        {
            Looks++;
            if (Slow is { } wait)
                await wait.Task.WaitAsync(cancel);
            if (Fails is { } problem)
                throw problem;
            return Newest is null ? null : Downloaded = Newest;
        }

        public void Install() => Installed = Downloaded;
    }

    [Fact]
    public Task A_version_that_came_out_after_one_was_ready_goes_in_with_the_same_restart() => Ui.Run(async () =>
    {
        var feed = new Feed { Newest = "0.2.466" };
        var updates = new UpdateViewModel(() => feed);
        await updates.CheckAsync();
        Assert.Equal("Update to 0.2.466: restart", updates.RestartText);
        feed.Newest = "0.2.467";
        await updates.RestartCommand.ExecuteAsync(null);
        Assert.Equal("0.2.467", feed.Installed);
    });

    [Fact]
    public Task It_keeps_looking_every_hour_while_one_waits_for_a_restart() => Ui.Run(async () =>
    {
        var feed = new Feed { Newest = "0.2.466" };
        var updates = new UpdateViewModel(() => feed);
        await updates.CheckAsync();
        Assert.False(updates.CheckDue(DateTimeOffset.Now));
        Assert.True(updates.CheckDue(DateTimeOffset.Now + UpdateViewModel.CheckEvery));
        feed.Newest = "0.2.467";
        await updates.CheckAsync();
        Assert.Equal("Update to 0.2.467: restart", updates.RestartText);
    });

    [Fact]
    public Task With_no_internet_the_one_already_downloaded_goes_in() => Ui.Run(async () =>
    {
        foreach (var problem in new Exception[] { new HttpRequestException("offline"), new NotSupportedException("anything else") })
        {
            var feed = new Feed { Newest = "0.2.466" };
            var updates = new UpdateViewModel(() => feed);
            await updates.CheckAsync();
            feed.Fails = problem;
            await updates.RestartCommand.ExecuteAsync(null);
            Assert.Equal("0.2.466", feed.Installed);
        }
    });

    [Fact]
    public Task A_restart_clicked_during_a_look_waits_for_it_and_says_so() => Ui.Run(async () =>
    {
        var feed = new Feed { Newest = "0.2.466" };
        var updates = new UpdateViewModel(() => feed);
        await updates.CheckAsync();
        (feed.Newest, feed.Slow) = ("0.2.467", new TaskCompletionSource());
        var look = updates.CheckAsync();
        var restart = updates.RestartCommand.ExecuteAsync(null);
        Assert.Equal("Getting the newest version…", updates.RestartText);
        Assert.False(updates.RestartCommand.CanExecute(null));
        Assert.Null(feed.Installed);
        feed.Slow.SetResult();
        await look;
        await restart;
        Assert.Equal((2, "0.2.467"), (feed.Looks, feed.Installed));
    });

    [Fact]
    public Task A_copy_that_was_not_installed_never_offers_one() => Ui.Run(async () =>
    {
        var feed = new Feed { Newest = "0.2.466", IsInstalled = false };
        var updates = new UpdateViewModel(() => feed);
        await updates.CheckAsync();
        await updates.RestartCommand.ExecuteAsync(null);
        Assert.Equal((false, 0, null), (updates.IsReady, feed.Looks, feed.Installed));
    });

    [Fact]
    public Task A_mac_gets_versions_first_only_when_asked() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Assert.False(app.Services.Settings.EarlyMacVersions);
        new SettingsViewModel(app.Services).EarlyMacVersions = true;
        Assert.True(app.Services.Settings.EarlyMacVersions);
        Assert.EndsWith("/releases/download/mac", GitHubUpdates.MacVersions(early: false), StringComparison.Ordinal);
        Assert.EndsWith("/releases/download/mac-early", GitHubUpdates.MacVersions(early: true), StringComparison.Ordinal);
    });
}
