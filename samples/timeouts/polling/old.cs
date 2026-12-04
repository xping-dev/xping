using System;
using System.Threading.Tasks;
using FluentAssertions;
using FluentAssertions.Extensions;
using NUnit.Framework;
using Xunit;

namespace Acme.Queue.Tests;

public class PollingTests
{
    [Test]
    public void AfterInMilliseconds()
    {
        var queue = Queue.Start();
        Assert.That(() => queue.Count, Is.EqualTo(0).After(500));
    }

    [Test]
    public void AfterWithAPollingInterval()
    {
        var queue = Queue.Start();
        Assert.That(() => queue.Count, Is.EqualTo(0).After(500, 50));
    }

    [Test]
    public void AfterInSeconds()
    {
        var queue = Queue.Start();
        Assert.That(() => queue.Count, Is.EqualTo(0).After(1).Seconds);
    }

    [Test]
    public void AfterInMinutes()
    {
        var queue = Queue.Start();
        Assert.That(() => queue.IsDrained, Is.True.After(1).Minutes);
    }

    [Test]
    public void AfterInMilliSecondsPolledEvery()
    {
        var queue = Queue.Start();
        Assert.That(() => queue.Count, Is.EqualTo(0).After(500).MilliSeconds.PollEvery(50).MilliSeconds);
    }
}

public class FluentPollingTests
{
    [Fact]
    public void NotThrowAfter()
    {
        var queue = Queue.Start();
        Action act = () => queue.Drain();
        act.Should().NotThrowAfter(500.Milliseconds(), 50.Milliseconds());
    }

    [Fact]
    public async Task NotThrowAfterAsync()
    {
        var queue = Queue.Start();
        Func<Task> act = () => queue.DrainAsync();
        await act.Should().NotThrowAfterAsync(TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(50));
    }
}
