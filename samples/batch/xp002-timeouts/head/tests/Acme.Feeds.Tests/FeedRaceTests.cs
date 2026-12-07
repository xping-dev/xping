using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Acme.Feeds.Tests;

public class FeedRaceTests
{
    [Fact]
    public async Task RacesADelayArgument()
    {
        var work = Feed.RefreshAsync();
        var winner = await Task.WhenAny(work, Task.Delay(2000));
        Assert.Same(work, winner);
    }

    [Fact]
    public async Task RacesADelayInAnArray()
    {
        var work = Feed.RefreshAsync();
        var winner = await Task.WhenAny(new[] { work, Task.Delay(TimeSpan.FromSeconds(2)) });
        Assert.Same(work, winner);
    }

    [Fact]
    public async Task RacesADelayInACollection()
    {
        var work = Feed.RefreshAsync();
        var winner = await Task.WhenAny([work, Task.Delay(Timeout.Infinite)]);
        Assert.Same(work, winner);
    }

    [Fact]
    public async Task RacesADelayLocal()
    {
        using var cts = new CancellationTokenSource();
        var work = Feed.RefreshAsync();
        var timeout = Task.Delay(2000, cts.Token);
        var winner = await Task.WhenAny(work, timeout);
        Assert.Same(work, winner);
    }

    [Fact]
    public async Task PausesBeforeRefreshing()
    {
        await Task.Delay(1000);
        Thread.Sleep(1000);
        await Feed.RefreshAsync();
    }
}
