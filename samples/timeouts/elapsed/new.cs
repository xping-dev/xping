using System;
using System.Diagnostics;
using FluentAssertions;
using FluentAssertions.Extensions;
using NUnit.Framework;
using Shouldly;
using Xunit;

namespace Acme.Search.Tests;

public class ElapsedConditionTests
{
    private const int MaxMs = 2000;

    [Fact]
    public void ConditionOnElapsedMilliseconds()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.True(sw.ElapsedMilliseconds < 2000);
    }

    [Fact]
    public void MirroredDurationCondition()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.True(TimeSpan.FromSeconds(2) > sw.Elapsed);
    }

    [Fact]
    public void MirroredConstantCondition()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.True(MaxMs > sw.ElapsedMilliseconds);
    }

    [Fact]
    public void FalseLowerBoundIsAnUpperBound()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.False(sw.ElapsedMilliseconds > 2000);
    }

    [Fact]
    public void ScaledUnits()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.True(sw.Elapsed.TotalSeconds < 2);
        Assert.True(sw.Elapsed.TotalMilliseconds <= 2000);
        Assert.True(sw.Elapsed.Ticks < 20_000_000);
    }

    [Fact]
    public void ElapsedLocal()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        var minutes = sw.Elapsed.TotalMinutes;
        Assert.True(minutes < 1);
    }

    [Fact]
    public void ElapsedSinceATimestamp()
    {
        long start = Stopwatch.GetTimestamp();
        Search.Run("apple");
        Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void InRange()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.InRange(sw.ElapsedMilliseconds, 0, 2000);
    }

    [Fact]
    public void BoundOnAnotherRoot()
    {
        var sw = Stopwatch.StartNew();
        var results = Search.Run("apple");
        Assert.True(sw.ElapsedMilliseconds < 2000 && results.Count <= 10);
    }

    [Fact]
    public void LowerAndUpperBound()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.True(sw.ElapsedMilliseconds >= 100 && sw.ElapsedMilliseconds < 2000);
    }

    [Fact]
    public void EitherBoundIsNotALimit()
    {
        var sw = Stopwatch.StartNew();
        var cached = Search.Run("apple").Cached;
        Assert.True(sw.ElapsedMilliseconds < 250 || cached);
    }

    [Fact]
    public void LowerBoundAloneIsNotALimit()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.True(sw.ElapsedMilliseconds > 100);
    }

    [Fact]
    public void StopwatchTicksAreUnresolved()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.True(sw.ElapsedTicks < 20_000_000);
    }
}

public class ElapsedConstraintTests
{
    [Test]
    public void IsLessThan()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.That(sw.ElapsedMilliseconds, Is.LessThan(2000));
    }

    [Test]
    public void IsAtMostADuration()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.That(sw.Elapsed, Is.AtMost(TimeSpan.FromSeconds(2)));
    }

    [Test]
    public void IsNotGreaterThanIsAnUpperBound()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.That(sw.ElapsedMilliseconds, Is.Not.GreaterThan(2000));
    }

    [Test]
    public void IsNotLessThanIsALowerBound()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.That(sw.ElapsedMilliseconds, Is.Not.LessThan(100));
    }

    [Test]
    public void OrIsNotALimit()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.That(sw.ElapsedMilliseconds, Is.LessThan(250).Or.EqualTo(0));
    }
}

public class ElapsedFluentTests
{
    [Fact]
    public void BeLessThanOnElapsed()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        sw.Elapsed.Should().BeLessThan(2.Seconds());
    }

    [Fact]
    public void ExecutionTimeOfAnAction()
    {
        Action act = () => Search.Run("apple");
        act.ExecutionTime().Should().BeLessThanOrEqualTo(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void ExecutionTimeOfAMember()
    {
        var sut = new SearchIndex();
        sut.ExecutionTimeOf(s => s.Rebuild()).Should().BeLessThan(2.Seconds());
    }

    [Fact]
    public void ShouldBeLessThan()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        sw.ElapsedMilliseconds.ShouldBeGreaterThan(0);
    }
}
