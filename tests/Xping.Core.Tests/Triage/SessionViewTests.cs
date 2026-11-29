// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Triage;
using Xping.Core.Triage.Indexes;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Core.Tests.Triage;

public sealed class SessionViewTests
{
    private static SessionView View(int failures, int passes)
    {
        List<TestExecution> executions =
        [
            .. Enumerable.Range(0, failures).Select(i =>
                TestSessionFactory.Execution($"Fail{i}", TestOutcome.Failed, errorMessage: "boom")),
            .. Enumerable.Range(0, passes).Select(i =>
                TestSessionFactory.Execution($"Pass{i}"))
        ];

        return SessionView.For(TestSessionFactory.Session(0, executions), index: 0);
    }

    /// <summary>
    /// A timed-out test has to count as a failure everywhere a failed one does. Every "did this go
    /// wrong" check used to compare against <c>Failed</c> alone, and a check left behind would report
    /// a session that ended with a hung test as having ended green.
    /// </summary>
    [Fact]
    public void ATimedOutTestCountsAsAFailureOfItsSession()
    {
        SessionView view = SessionView.For(
            TestSessionFactory.Session(
                0,
                [
                    TestSessionFactory.Execution("Hangs", TestOutcome.Timeout, errorMessage: "killed"),
                    TestSessionFactory.Execution("Passes")
                ]),
            index: 0);

        Assert.Equal(2, view.Tests);
        Assert.Equal(1, view.Failures);
    }

    [Fact]
    public void ASessionThatFailedWidelyAndOftenIsFlaggedEnvironmental()
    {
        // 12 of 30 tests: over the rate, over the count.
        SessionView view = View(failures: 12, passes: 18);

        Assert.True(view.IsLikelyEnvironmental);
        Assert.Equal(30, view.Tests);
        Assert.Equal(12, view.Failures);
    }

    [Fact]
    public void ExactlyAtBothThresholdsCounts()
    {
        // 10 of 33 is 0.303 — the first rate above 0.30 that also clears the minimum count.
        SessionView view = View(failures: 10, passes: 23);

        Assert.True(view.IsLikelyEnvironmental);
    }

    [Fact]
    public void BelowTheRateIsNotEnvironmentalHoweverManyFailed()
    {
        // 20 failures, but only a fifth of the suite. That is a bad day for twenty tests, not for
        // the machine.
        SessionView view = View(failures: 20, passes: 80);

        Assert.False(view.IsLikelyEnvironmental);
    }

    [Fact]
    public void BelowTheFailureCountIsNotEnvironmentalHoweverHighTheRate()
    {
        // The guard that stops a tiny suite being called an outage: 4 of 5 is 80% and means nothing.
        SessionView view = View(failures: 4, passes: 1);

        Assert.False(view.IsLikelyEnvironmental);
        Assert.Equal(0.8, view.FailureRate);
    }

    [Fact]
    public void OneFailureShortOfTheCountIsNotEnvironmental()
    {
        SessionView view = View(failures: 9, passes: 11);

        Assert.False(view.IsLikelyEnvironmental);
    }

    [Fact]
    public void ATestThatPassedOnRetryDoesNotCountAgainstItsSession()
    {
        // Judged on the last attempt, like every other question about how a session ended.
        TestSession session = TestSessionFactory.Session(
            0,
            [
                TestSessionFactory.Execution("Alpha", TestOutcome.Failed, attempt: 1, errorMessage: "boom"),
                TestSessionFactory.Execution("Alpha", TestOutcome.Passed, attempt: 2)
            ]);

        SessionView view = SessionView.For(session, index: 0);

        Assert.Equal(1, view.Tests);
        Assert.Equal(0, view.Failures);
    }

    [Fact]
    public void AnEmptySessionHasNoFailureRateRatherThanADivisionByZero()
    {
        SessionView view = SessionView.For(TestSessionFactory.Session(0, []), index: 0);

        Assert.Equal(0, view.FailureRate);
        Assert.False(view.IsLikelyEnvironmental);
    }

    [Fact]
    public void PartialityIsAPropertyOfTheWindowAndNotOfTheSession()
    {
        // The same run, measured twice. Six tests is the whole suite in one window and a tenth of it
        // in another, and only the window can say which — which is why SessionView.For leaves the
        // flag alone and AnalysisContext sets it.
        TestSession small = TestSessionFactory.Session(1, [.. Names(6)]);

        AnalysisContext alone = TestSessionFactory.Context(
            TestSessionFactory.Session(0, [.. Names(6)]), small);

        AnalysisContext beside = TestSessionFactory.Context(
            TestSessionFactory.Session(0, [.. Names(60)]), small);

        Assert.False(ViewOf(alone, small).IsPartial);
        Assert.Equal(0, alone.PartialSessionCount);

        Assert.True(ViewOf(beside, small).IsPartial);
        Assert.Equal(1, beside.PartialSessionCount);
    }

    [Fact]
    public void ARunCoveringExactlyHalfTheSuiteIsStillARunOfIt()
    {
        // The threshold is a floor the session has to fall below, not one it has to clear. Half is
        // the last size that still counts, so the boundary is pinned rather than left to a rounding
        // argument in a review.
        TestSession half = TestSessionFactory.Session(1, [.. Names(5)]);

        AnalysisContext context = TestSessionFactory.Context(
            TestSessionFactory.Session(0, [.. Names(10)]), half);

        Assert.False(ViewOf(context, half).IsPartial);
    }

    [Fact]
    public void AWindowInWhichNothingRanHasNoSuiteToBePartOf()
    {
        // Every session empty makes the anchor zero, and a share of zero is a division nobody wants
        // to be surprised by.
        AnalysisContext context = TestSessionFactory.Context(
            TestSessionFactory.Session(0, []), TestSessionFactory.Session(1, []));

        Assert.Equal(0, context.PartialSessionCount);
    }

    [Fact]
    public void APartialSessionIsPartialHoweverMuchOfTheSuiteItRan()
    {
        // Sixteen of seventeen clears the half-suite threshold by a mile, and the count alone would
        // call it a run of the suite. The producer said it stopped early, so its silences say nothing.
        TestSession stopped = TestSessionFactory.Partial(TestSessionFactory.Session(1, [.. Names(16)]));

        AnalysisContext context = TestSessionFactory.Context(
            TestSessionFactory.Session(0, [.. Names(17)]), stopped);

        Assert.True(ViewOf(context, stopped).ReportedPartial);
        Assert.True(ViewOf(context, stopped).IsPartial);
        Assert.Equal(1, context.PartialSessionCount);
    }

    [Fact]
    public void ACompleteSessionFallsBackToTheThreshold()
    {
        // Complete says the run finished, not that nothing was filtered, so a run of one test out of
        // seventeen is still judged by the threshold.
        TestSession small = TestSessionFactory.Session(1, [.. Names(1)]);

        AnalysisContext context = TestSessionFactory.Context(
            TestSessionFactory.Session(0, [.. Names(17)]), small);

        Assert.Null(ViewOf(context, small).ReportedPartial);
        Assert.True(ViewOf(context, small).IsPartial);
    }

    private static IEnumerable<string> Names(int count) =>
        Enumerable.Range(0, count).Select(i => $"T{i:00}");

    private static SessionView ViewOf(AnalysisContext context, TestSession session) =>
        context.SessionViewFor(session.SessionId)!;
}
