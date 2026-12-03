// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Evidence.Trx;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Evidence.Tests.Trx;

/// <summary>Durations, times and the session's state (Spec 021 §8, §9).</summary>
public sealed class TrxTimeTests
{
    [Theory]
    [InlineData("00:00:00.1234567", 1_234_567)]
    [InlineData("00:00:00", 0)]
    [InlineData("1.02:03:04.5000000", 937_845_000_000)]
    [InlineData(" 00:00:01 ", 10_000_000)]
    public void ADurationIsReadToTheTick(string text, long ticks) =>
        Assert.Equal(TimeSpan.FromTicks(ticks), TrxDurations.Parse(text));

    [Theory]
    [InlineData("-00:00:01")]
    [InlineData("1,5 s")]
    [InlineData("")]
    [InlineData("00:00:60")]
    [InlineData(null)]
    public void ANegativeOrUnreadableDurationIsAbsent(string? text) => Assert.Null(TrxDurations.Parse(text));

    [Fact]
    public async Task TheDurationIsReadToTheTick()
    {
        TestSession session = await TrxSamples.SessionAsync("generic/times.trx");

        Assert.Equal(TimeSpan.FromTicks(1_234_567), Assert.Single(TrxSamples.Named(session, "ToTheTick")).Duration);
        Assert.Equal(new TimeSpan(1, 2, 3, 4, 500), Assert.Single(TrxSamples.Named(session, "OverADay")).Duration);
        Assert.Null(Assert.Single(TrxSamples.Named(session, "Negative")).Duration);
        Assert.Null(Assert.Single(TrxSamples.Named(session, "Unreadable")).Duration);
    }

    [Fact]
    public async Task ATestThatDidntRunHasNoDurationOrStart()
    {
        TestSession times = await TrxSamples.SessionAsync("generic/times.trx");
        TestSession outcomes = await TrxSamples.SessionAsync("generic/outcomes.trx");

        TestExecution neverRan = Assert.Single(TrxSamples.Named(times, "NeverRan"));
        Assert.Equal((null, null), (neverRan.Duration, neverRan.StartedAt));
        Assert.All(
            outcomes.Executions.Where(e => e.Outcome is TestOutcome.Skipped or TestOutcome.NotExecuted),
            e => Assert.Equal((null, null), (e.Duration, e.StartedAt)));
    }

    [Fact]
    public async Task AnInconclusiveTestKeepsItsDuration()
    {
        TestSession session = await TrxSamples.SessionAsync("generic/outcomes.trx");

        TestExecution inconclusive = Assert.Single(TrxSamples.Named(session, "Inconclusive"));
        Assert.Equal(TimeSpan.FromTicks(123_456), inconclusive.Duration);
        Assert.NotNull(inconclusive.StartedAt);
    }

    [Fact]
    public async Task ATimestampWithoutAnOffsetIsAbsent()
    {
        TestSession session = await TrxSamples.SessionAsync("generic/times.trx");

        Assert.Null(Assert.Single(TrxSamples.Named(session, "Unreadable")).StartedAt);
        Assert.Equal(new DateTime(2026, 11, 30, 8, 15, 1, DateTimeKind.Utc), Assert.Single(TrxSamples.Named(session, "ToTheTick")).StartedAt);
        Assert.Equal(new DateTime(2026, 11, 30, 8, 15, 1, 500, DateTimeKind.Utc), Assert.Single(TrxSamples.Named(session, "Negative")).StartedAt);
    }

    [Fact]
    public async Task TheSessionTimesComeFromTimes()
    {
        TestSession times = await TrxSamples.SessionAsync("generic/times.trx");
        TestSession reversed = await TrxSamples.SessionAsync("generic/no-summary.trx");

        Assert.Equal(new DateTime(2026, 11, 30, 8, 15, 0, DateTimeKind.Utc), times.StartedAt);
        Assert.Equal(new DateTime(2026, 11, 30, 8, 15, 5, 500, DateTimeKind.Utc), times.EndedAt);

        // A finish before the start is dropped.
        Assert.Equal(new DateTime(2026, 11, 30, 9, 15, 5, DateTimeKind.Utc), reversed.StartedAt);
        Assert.Null(reversed.EndedAt);
    }

    [Fact]
    public async Task AnAbortedRunIsPartial() =>
        Assert.Equal(TestSessionState.Partial, (await TrxSamples.SessionAsync("generic/aborted.trx")).State);

    [Theory]
    [InlineData("vstest-xunit-v2/crash.trx")]
    [InlineData("vstest-xunit-v3/crash.trx")]
    [InlineData("vstest-nunit4/crash.trx")]
    [InlineData("vstest-mstest4/crash.trx")]
    [InlineData("mtp-xunit-v3/crash.trx")]
    [InlineData("mtp-nunit4/crash.trx")]
    [InlineData("mtp-mstest4/crash.trx")]
    public async Task ACrashedTestHostMakesItPartial(string report) =>
        Assert.Equal(TestSessionState.Partial, (await TrxSamples.SessionAsync(report)).State);

    [Theory]
    [InlineData("vstest-xunit-v2/crash.trx")]
    [InlineData("vstest-xunit-v3/crash.trx")]
    [InlineData("vstest-nunit4/crash.trx")]
    [InlineData("vstest-mstest4/crash.trx")]
    [InlineData("mtp-xunit-v3/crash.trx")]
    public async Task ACrashCanLeaveNoResults(string report) =>
        Assert.Empty((await TrxSamples.SessionAsync(report)).Executions);

    [Theory]
    [InlineData("mtp-nunit4/crash.trx", 7)]
    [InlineData("mtp-mstest4/crash.trx", 12)]
    public async Task MTPKeepsTheResultsWrittenBeforeACrash(string report, int executions) =>
        Assert.Equal(executions, (await TrxSamples.SessionAsync(report)).Executions.Count);

    [Fact]
    public async Task AnAbortedResultMakesItPartial() =>
        Assert.Equal(TestSessionState.Partial, (await TrxSamples.SessionAsync("generic/outcomes.trx")).State);

    [Theory]
    [InlineData("vstest-xunit-v2/cart.trx")]
    [InlineData("vstest-xunit-v3/cart.trx")]
    [InlineData("mtp-xunit-v3/retry-1.trx")]
    [InlineData("mtp-nunit4/retry-1.trx")]
    [InlineData("mtp-mstest4/retry-1.trx")]
    [InlineData("generic/run-infos-failed.trx")]
    public async Task LinesThatOnlySayTestsFailedAreNoCrash(string report) =>
        Assert.Equal(TestSessionState.Complete, (await TrxSamples.SessionAsync(report)).State);

    [Fact]
    public async Task AnyOtherRunInfoErrorIsACrash() =>
        Assert.Equal(TestSessionState.Partial, (await TrxSamples.SessionAsync("generic/run-infos-aborted.trx")).State);

    [Theory]
    [InlineData("generic/no-summary.trx")]
    [InlineData("generic/basic.trx")]
    public async Task ARunThatShowsNoStopIsComplete(string report) =>
        Assert.Equal(TestSessionState.Complete, (await TrxSamples.SessionAsync(report)).State);
}
