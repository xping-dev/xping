// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Tests.Timeouts;

/// <summary>Elapsed-time assertions, completion checks, polling and helpers (Spec 014 §8–§10), one case at a time.</summary>
public sealed class ElapsedReaderTests
{
    private static readonly TimeoutValue Unresolved = new() { Kind = TimeoutValueKind.Unresolved };

    [Fact]
    public void AnElapsedUpperBoundIsATimeoutWithTheAssertionsSpanAndSubject()
    {
        string source = TimeoutHarness.XUnit("""
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.True(sw.ElapsedMilliseconds < 250 && result.Count <= 10);
            """);

        TimeoutFact timeout = TimeoutHarness.One(source);
        AssertionFact assertion = Assert.Single(AssertionsOf(source), a => a.Subject?.Root == "sw.ElapsedMilliseconds");

        Assert.Equal("elapsedAssertion", timeout.Source);
        Assert.Equal(Declared(250), timeout.Value);
        Assert.Equal(assertion.Span, timeout.Span);
        Assert.Equal(assertion.Subject!.Root, timeout.Subject);
        Assert.Equal("Assert.True(sw.ElapsedMilliseconds < 250 && result.Count <= 10)", timeout.Text);
    }

    [Theory]
    [InlineData("Assert.True(TimeSpan.FromMilliseconds(250) > sw.Elapsed);", "sw.Elapsed")]
    [InlineData("Assert.True(250 >= sw.ElapsedMilliseconds);", "sw.ElapsedMilliseconds")]
    [InlineData("Assert.False(sw.ElapsedMilliseconds > 250);", "sw.ElapsedMilliseconds")]
    [InlineData("Assert.True(!(sw.ElapsedMilliseconds >= 250));", "sw.ElapsedMilliseconds")]
    [InlineData("Assert.InRange(sw.ElapsedMilliseconds, 0, 250);", "sw.ElapsedMilliseconds")]
    [InlineData("Assert.True(sw.ElapsedMilliseconds >= 100 && sw.ElapsedMilliseconds < 250);", "sw.ElapsedMilliseconds")]
    public void EveryUpperBoundFormIsRead(string assertion, string subject)
    {
        TimeoutFact timeout = TimeoutHarness.One(TimeoutHarness.XUnit("var sw = System.Diagnostics.Stopwatch.StartNew();\n" + assertion));

        Assert.Equal(Declared(250), timeout.Value);
        Assert.Equal(subject, timeout.Subject);
    }

    [Theory]
    [InlineData("Assert.That(sw.ElapsedMilliseconds, Is.Not.LessThan(250));")]
    [InlineData("Assert.That(sw.ElapsedMilliseconds, Is.LessThan(250).Or.EqualTo(0));")]
    [InlineData("Assert.That(sw.ElapsedMilliseconds, Is.LessThan(250) | Is.EqualTo(0));")]
    [InlineData("Assert.That(sw.ElapsedMilliseconds < 250 || cached, Is.True);")]
    [InlineData("Assert.That(!(sw.ElapsedMilliseconds < 250 && cached), Is.True);")]
    public void ANegatedOrOredElapsedBoundIsNotATimeout(string assertion) =>
        Assert.Empty(TimeoutHarness.Single(NUnit("var sw = System.Diagnostics.Stopwatch.StartNew();\n" + assertion)));

    [Theory]
    [InlineData("Assert.That(sw.ElapsedMilliseconds, Is.Not.GreaterThan(250));")]
    [InlineData("Assert.That(sw.ElapsedMilliseconds, Is.Not.GreaterThanOrEqualTo(250));")]
    [InlineData("Assert.That(sw.ElapsedMilliseconds, Is.Not.AtLeast(250));")]
    [InlineData("Assert.That(sw.ElapsedMilliseconds, Is.LessThan(250).And.GreaterThan(10));")]
    [InlineData("Assert.That(sw.ElapsedMilliseconds < 250, Is.True);")]
    public void NUnitUpperBoundsAreRead(string assertion) =>
        Assert.Equal(Declared(250), TimeoutHarness.One(NUnit("var sw = System.Diagnostics.Stopwatch.StartNew();\n" + assertion)).Value);

    [Theory]
    [InlineData("Assert.True(sw.ElapsedMilliseconds > 100);")]
    [InlineData("Assert.True(sw.ElapsedMilliseconds >= 100);")]
    [InlineData("Assert.Equal(250, sw.ElapsedMilliseconds);")]
    [InlineData("Assert.NotInRange(sw.ElapsedMilliseconds, 0, 250);")]
    [InlineData("Assert.True(100 < sw.ElapsedMilliseconds);")]
    public void ALowerBoundOnElapsedIsNotATimeout(string assertion) =>
        Assert.Empty(TimeoutHarness.Single(TimeoutHarness.XUnit("var sw = System.Diagnostics.Stopwatch.StartNew();\n" + assertion)));

    [Theory]
    [InlineData("sw.ElapsedMilliseconds < 250", 250)]
    [InlineData("sw.Elapsed.TotalMilliseconds < 250", 250)]
    [InlineData("sw.Elapsed.TotalSeconds < 1.5", 1500)]
    [InlineData("sw.Elapsed.TotalMinutes < 2", 120_000)]
    [InlineData("sw.Elapsed.TotalHours < 1", 3_600_000)]
    [InlineData("sw.Elapsed.TotalDays < 1", 86_400_000)]
    [InlineData("sw.Elapsed.TotalMicroseconds < 250_000", 250)]
    [InlineData("sw.Elapsed.Ticks < 2_500_000", 250)]
    [InlineData("sw.Elapsed < TimeSpan.FromSeconds(2)", 2000)]
    [InlineData("Stopwatch.GetElapsedTime(start).TotalMilliseconds < 250", 250)]
    [InlineData("Stopwatch.GetElapsedTime(start) < 250.Milliseconds()", 250)]
    public void ElapsedUnitsConvertToMilliseconds(string condition, double ms) =>
        Assert.Equal(Declared(ms), TimeoutHarness.One(TimeoutHarness.XUnit($"Assert.True({condition});")).Value);

    [Theory]
    [InlineData("sw.ElapsedTicks < 250")]
    [InlineData("sw.ElapsedMilliseconds < TimeSpan.FromMilliseconds(250)")]
    [InlineData("sw.Elapsed < 250")]
    [InlineData("sw.ElapsedMilliseconds < Settings.MaxMs")]
    [InlineData("sw.ElapsedMilliseconds < -1")]
    public void AnElapsedBoundThatCantBeReadIsUnresolved(string condition) =>
        Assert.Equal(Unresolved, TimeoutHarness.One(TimeoutHarness.XUnit($"Assert.True({condition});")).Value);

    [Fact]
    public void AnElapsedLocalIsReadAsItsInitializer()
    {
        TimeoutFact timeout = TimeoutHarness.One(TimeoutHarness.XUnit("""
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var seconds = sw.Elapsed.TotalSeconds;
            Assert.True(seconds < 2);
            """));

        Assert.Equal(Declared(2000), timeout.Value);
        Assert.Equal("seconds", timeout.Subject);
    }

    [Fact]
    public void ALocalWrittenAgainIsNotElapsed() =>
        Assert.Empty(TimeoutHarness.Single(TimeoutHarness.XUnit("""
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var ms = sw.ElapsedMilliseconds;
            ms = 0;
            Assert.True(ms < 250);
            """)));

    [Theory]
    [InlineData("act.Should().CompleteWithin(250.Milliseconds());", "act.Should().CompleteWithin(250.Milliseconds())")]
    [InlineData("await act.Should().CompleteWithinAsync(TimeSpan.FromMilliseconds(250));", "act.Should().CompleteWithinAsync(TimeSpan.FromMilliseconds(250))")]
    [InlineData("Should.CompleteIn(() => Syncer.Run(), TimeSpan.FromMilliseconds(250));", "Should.CompleteIn(() => Syncer.Run(), TimeSpan.FromMilliseconds(250))")]
    [InlineData("Shouldly.Should.CompleteIn(() => Syncer.Run(), TimeSpan.FromMilliseconds(250), \"fast\");", "Shouldly.Should.CompleteIn(() => Syncer.Run(), TimeSpan.FromMilliseconds(250), \"fast\")")]
    public void ACompletionCheckIsATimeoutWithTheAssertionsSpan(string statement, string text)
    {
        TimeoutFact timeout = TimeoutHarness.One(TimeoutHarness.XUnit("Action act = () => Syncer.Run();\n" + statement));

        Assert.Equal("elapsedAssertion", timeout.Source);
        Assert.Equal(Declared(250), timeout.Value);
        Assert.Null(timeout.Subject);
        Assert.Equal(text, timeout.Text);
    }

    [Theory]
    [InlineData("Is.EqualTo(0).After(250)", 250)]
    [InlineData("Is.EqualTo(0).After(250, 10)", 250)]
    [InlineData("Is.EqualTo(0).After(250).MilliSeconds", 250)]
    [InlineData("Is.EqualTo(0).After(2).Seconds", 2000)]
    [InlineData("Is.EqualTo(0).After(2).Seconds.PollEvery(100).MilliSeconds", 2000)]
    [InlineData("Is.True.After(1).Minutes", 60_000)]
    [InlineData("Is.EqualTo(0).After(Delay)", 500)]
    public void PollingUnitLinksScaleTheLimit(string constraint, double ms)
    {
        TimeoutFact timeout = TimeoutHarness.One(NUnit($"Assert.That(() => queue.Count, {constraint});", "private const int Delay = 500;"));

        Assert.Equal("polling", timeout.Source);
        Assert.Equal(Declared(ms), timeout.Value);
    }

    [Fact]
    public void NUnitPollingIsReadInNUnitTestsOnly() =>
        Assert.Empty(TimeoutHarness.Single(TimeoutHarness.XUnit("Assert.That(() => queue.Count, Is.EqualTo(0).After(250));")));

    [Theory]
    [InlineData("act.Should().NotThrowAfter(250.Milliseconds(), 10.Milliseconds());")]
    [InlineData("await act.Should().NotThrowAfterAsync(TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(10));")]
    public void FluentAssertionsPollingIsALimit(string statement)
    {
        TimeoutFact timeout = TimeoutHarness.One(TimeoutHarness.XUnit("Action act = () => Syncer.Run();\n" + statement));

        Assert.Equal("polling", timeout.Source);
        Assert.Equal(Declared(250), timeout.Value);
    }

    [Fact]
    public void AHelperTimeoutIsFoldedWithTheCallersArgument()
    {
        IReadOnlyList<TimeoutFact> timeouts = TimeoutHarness.Single(TimeoutHarness.XUnit(
            """
            var limit = TimeSpan.FromMilliseconds(250);
            await RunWithin(limit);
            await RunWithin(TimeSpan.FromSeconds(Seconds));
            """,
            """
            private const int Seconds = 2;

            private static async Task RunWithin(TimeSpan timeout, int retries = 3)
            {
                var limit = TimeSpan.FromMinutes(1);
                using var cts = new CancellationTokenSource(timeout);
                await Syncer.RunAsync().WaitAsync(cts.Token);
            }
            """));

        Assert.Equal([Declared(250), Declared(2000)], [.. timeouts.Select(t => t.Value)]);
        Assert.All(timeouts, t => Assert.Equal("new CancellationTokenSource(timeout)", t.Text));
    }

    [Fact]
    public void ADefaultValueIsReadInTheHelper() =>
        Assert.Equal(Declared(500), TimeoutHarness.One(TimeoutHarness.XUnit(
            "await RunWithin();",
            """
            private const int Default = 500;

            private static async Task RunWithin(int ms = Default)
            {
                using var cts = new CancellationTokenSource(ms);
                await Syncer.RunAsync(cts.Token);
            }
            """)).Value);

    [Theory]
    [InlineData("await RunAll(250, 500);")]
    [InlineData("await RunAll(Lookup(250));")]
    public void AnUnmappedHelperParameterMakesTheTimeoutUnresolved(string call)
    {
        TimeoutFact timeout = TimeoutHarness.One(TimeoutHarness.XUnit(call, """
            private static async Task RunAll(params int[] limits)
            {
                using var cts = new CancellationTokenSource(limits);
                await Syncer.RunAsync(cts.Token);
            }
            """));

        Assert.Equal(Unresolved, timeout.Value);
    }

    [Theory]
    [InlineData("limit = limit * 10;")]
    [InlineData("limit = Timeout.InfiniteTimeSpan;")]
    [InlineData("Widen(ref limit);")]
    public void AHelperParameterWrittenAgainMakesTheTimeoutUnresolved(string write)
    {
        TimeoutFact timeout = TimeoutHarness.One(TimeoutHarness.XUnit("await RunWithin(TimeSpan.FromMilliseconds(250));", $$"""
            private static async Task RunWithin(TimeSpan limit)
            {
                {{write}}
                using var cts = new CancellationTokenSource(limit);
                await Syncer.RunAsync(cts.Token);
            }

            private static void Widen(ref TimeSpan value) => value *= 10;
            """));

        Assert.Equal(Unresolved, timeout.Value);
    }

    [Fact]
    public void AHelperTokenParameterIsNotATimeout() =>
        Assert.Empty(TimeoutHarness.Single(TimeoutHarness.XUnit("await Run(CancellationToken.None);", """
            private static async Task Run(CancellationToken token)
            {
                await Syncer.RunAsync().WaitAsync(token);
            }
            """)));

    [Fact]
    public void ANestedOrOverloadedHelperGivesNothing() =>
        Assert.Empty(TimeoutHarness.Single(TimeoutHarness.XUnit("await Outer(); Twice(1);", """
            private static Task Outer() => Inner();

            private static async Task Inner()
            {
                using var cts = new CancellationTokenSource(250);
                await Syncer.RunAsync(cts.Token);
            }

            private static void Twice(int a) => new CancellationTokenSource(250).Dispose();

            private static void Twice(long a) => new CancellationTokenSource(250).Dispose();
            """)));

    [Fact]
    public void AnElapsedAssertionInAHelperIsReadInTheCallersTerms()
    {
        TimeoutFact timeout = TimeoutHarness.One(TimeoutHarness.XUnit(
            """
            var sw = System.Diagnostics.Stopwatch.StartNew();
            AssertFasterThan(sw.ElapsedMilliseconds, 250);
            """,
            """
            private static void AssertFasterThan(long elapsed, long maxMs) => Assert.True(elapsed < maxMs);
            """));

        Assert.Equal(Declared(250), timeout.Value);
        Assert.Equal("sw.ElapsedMilliseconds", timeout.Subject);
        Assert.Equal("Assert.True(elapsed < maxMs)", timeout.Text);
    }

    private static TimeoutValue Declared(double ms) => new() { Kind = TimeoutValueKind.Declared, Ms = ms };

    private static IReadOnlyList<AssertionFact> AssertionsOf(string source)
    {
        SourceFilePair pair = new("Tests.cs", null, FileChangeStatus.Added, "csharp", null, source);
        FileFacts facts = new CSharpTestAnalyzer().Analyze(pair, TestContext.Current.CancellationToken);
        return Assert.Single(facts.New!.Tests).Assertions;
    }

    private static string NUnit(string body, string members = "") => $$"""
        using System;
        using NUnit.Framework;

        namespace Acme.Tests;

        public class SyncTests
        {
            [Test]
            public void Syncs()
            {
                {{body}}
            }

            {{members}}
        }
        """;
}
