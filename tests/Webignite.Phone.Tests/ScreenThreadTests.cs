namespace Webignite.Phone.Tests;

/// <summary>
/// The screens' lists are only ever touched on the phone's screen thread, so the tests need one too: xunit.runner.json
/// gives them a single thread that everything awaited comes back to. Without it a list being read again could change on
/// one thread while a test went through it on another.
/// </summary>
public sealed class ScreenThreadTests
{
    [Fact]
    public async Task What_is_awaited_comes_back_to_the_same_thread()
    {
        Assert.NotNull(SynchronizationContext.Current);
        var stop = TestContext.Current.CancellationToken;
        var screen = Environment.CurrentManagedThreadId;
        for (var i = 0; i < 20; i++)
        {
            await Task.WhenAll(Task.Delay(1, stop), Task.Run(() => { }, stop));
            Assert.Equal(screen, Environment.CurrentManagedThreadId);
        }
    }
}
