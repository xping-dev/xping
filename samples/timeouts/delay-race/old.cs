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
        var winner = await Task.WhenAny(work, Task.Delay(250));
        Assert.Same(work, winner);
    }

    [Fact]
    public async Task RacesADelayInAnArray()
    {
        var work = Feed.RefreshAsync();
        var winner = await Task.WhenAny(new[] { work, Task.Delay(TimeSpan.FromMilliseconds(250)) });
        Assert.Same(work, winner);
    }

    [Fact]
    public async Task RacesADelayInACollection()
    {
        var work = Feed.RefreshAsync();
        var winner = await Task.WhenAny([work, Task.Delay(250)]);
        Assert.Same(work, winner);
    }

    [Fact]
    public async Task RacesADelayLocal()
    {
        using var cts = new CancellationTokenSource();
        var work = Feed.RefreshAsync();
        var timeout = Task.Delay(250, cts.Token);
        var winner = await Task.WhenAny(work, timeout);
        Assert.Same(work, winner);
    }

    [Fact]
    public async Task PausesBeforeRefreshing()
    {
        await Task.Delay(100);
        Thread.Sleep(100);
        await Feed.RefreshAsync();
    }
}
