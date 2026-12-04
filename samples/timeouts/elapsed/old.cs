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
    private const int MaxMs = 250;

    [Fact]
    public void ConditionOnElapsedMilliseconds()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.True(sw.ElapsedMilliseconds < 250);
    }

    [Fact]
    public void MirroredDurationCondition()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.True(TimeSpan.FromMilliseconds(250) > sw.Elapsed);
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
        Assert.False(sw.ElapsedMilliseconds > 250);
    }

    [Fact]
    public void ScaledUnits()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.True(sw.Elapsed.TotalSeconds < 0.25);
        Assert.True(sw.Elapsed.TotalMilliseconds <= 250);
        Assert.True(sw.Elapsed.Ticks < 2_500_000);
    }

    [Fact]
    public void ElapsedLocal()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        var minutes = sw.Elapsed.TotalMinutes;
        Assert.True(minutes < 0.5);
    }

    [Fact]
    public void ElapsedSinceATimestamp()
    {
        long start = Stopwatch.GetTimestamp();
        Search.Run("apple");
        Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public void InRange()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.InRange(sw.ElapsedMilliseconds, 0, 250);
    }

    [Fact]
    public void BoundOnAnotherRoot()
    {
        var sw = Stopwatch.StartNew();
        var results = Search.Run("apple");
        Assert.True(sw.ElapsedMilliseconds < 250 && results.Count <= 10);
    }

    [Fact]
    public void LowerAndUpperBound()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.True(sw.ElapsedMilliseconds >= 100 && sw.ElapsedMilliseconds < 250);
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
        Assert.True(sw.ElapsedTicks < 2_500_000);
    }
}

public class ElapsedConstraintTests
{
    [Test]
    public void IsLessThan()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.That(sw.ElapsedMilliseconds, Is.LessThan(250));
    }

    [Test]
    public void IsAtMostADuration()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.That(sw.Elapsed, Is.AtMost(TimeSpan.FromMilliseconds(250)));
    }

    [Test]
    public void IsNotGreaterThanIsAnUpperBound()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        Assert.That(sw.ElapsedMilliseconds, Is.Not.GreaterThan(250));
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
        sw.Elapsed.Should().BeLessThan(250.Milliseconds());
    }

    [Fact]
    public void ExecutionTimeOfAnAction()
    {
        Action act = () => Search.Run("apple");
        act.ExecutionTime().Should().BeLessThanOrEqualTo(TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public void ExecutionTimeOfAMember()
    {
        var sut = new SearchIndex();
        sut.ExecutionTimeOf(s => s.Rebuild()).Should().BeLessThan(250.Milliseconds());
    }

    [Fact]
    public void ShouldBeLessThan()
    {
        var sw = Stopwatch.StartNew();
        Search.Run("apple");
        sw.ElapsedMilliseconds.ShouldBeLessThan(250);
    }
}
