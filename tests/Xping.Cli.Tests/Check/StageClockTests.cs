// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Check;
using Xping.Core.Results;

namespace Xping.Cli.Tests.Check;

/// <summary>The stage times of a check (Spec 038 §7.1, §9).</summary>
public sealed class StageClockTests
{
    private static readonly DateTimeOffset ProcessStart = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void StagesAreListedOnceInTheFixedOrder()
    {
        var time = new ManualTime(ProcessStart.AddMilliseconds(400));
        var clock = new StageClock(time, ProcessStart);

        clock.Run(CheckStages.Rules, () => time.Advance(20));
        clock.Run(CheckStages.Git, () => time.Advance(100));
        clock.Add(new StageTiming(CheckStages.Policy, 1));
        clock.Run(CheckStages.Analysis, () => time.Advance(300));
        clock.Run(CheckStages.Provider, () => time.Advance(5));
        clock.Run(CheckStages.Git, () => time.Advance(50));

        Assert.Equal(
            [
                new StageTiming("startup", 400), new StageTiming("provider", 5), new StageTiming("git", 150),
                new StageTiming("analysis", 300), new StageTiming("rules", 20), new StageTiming("policy", 1),
            ],
            clock.Stages);
    }

    [Fact]
    public void TimeBetweenStagesIsAddedToItsOwnStage()
    {
        // §4.4: the identity scan runs between the result listing and the import.
        var time = new ManualTime(ProcessStart);
        var clock = new StageClock(time, ProcessStart);

        clock.Run(CheckStages.Import, () => time.Advance(30));
        clock.Run(CheckStages.Analysis, () => time.Advance(200));
        clock.Run(CheckStages.Import, () => time.Advance(70));

        Assert.Equal(
            [new StageTiming("startup", 0), new StageTiming("analysis", 200), new StageTiming("import", 100)],
            clock.Stages);
    }

    [Fact]
    public void StartedAtIsTheProcessStart()
    {
        var time = new ManualTime(ProcessStart.AddMilliseconds(750));
        var clock = new StageClock(time, ProcessStart.ToOffset(TimeSpan.FromHours(2)));
        time.Advance(1_250);

        CheckTiming timing = clock.Timing();

        Assert.Equal(ProcessStart, timing.StartedAt);
        Assert.Equal(TimeSpan.Zero, timing.StartedAt.Offset);
        Assert.Equal(2_000, timing.DurationMs);
        Assert.Equal(new StageTiming("startup", 750), Assert.Single(timing.Stages));
    }

    [Fact]
    public void AnErrorAfterAnalysisStillListsGitAndAnalysis()
    {
        // As CheckPipeline does: the diff's stages go in as soon as Analyze returns, so a stage that
        // throws later still leaves them, and its own time.
        var time = new ManualTime(ProcessStart);
        var clock = new StageClock(time, ProcessStart);
        clock.Add(new StageTiming(CheckStages.Git, 120));
        clock.Add(new StageTiming(CheckStages.Analysis, 900));

        Assert.Throws<InvalidOperationException>(() => clock.Run<int>(CheckStages.Rules, () =>
        {
            time.Advance(15);
            throw new InvalidOperationException("a bug");
        }));

        Assert.Equal(["startup", "git", "analysis", "rules"], clock.Stages.Select(stage => stage.Name));
        Assert.Equal(15, clock.Stages[^1].DurationMs);
    }

    [Fact]
    public void AStartTimeAfterNowIsNoNegativeStartup()
    {
        var clock = new StageClock(new ManualTime(ProcessStart), ProcessStart.AddSeconds(5));

        Assert.Equal(new StageTiming("startup", 0), Assert.Single(clock.Stages));
    }

    [Fact]
    public void AnUnknownStageIsRejected()
    {
        var clock = new StageClock(new ManualTime(ProcessStart), ProcessStart);

        Assert.Throws<ArgumentException>(() => clock.Run("deepen", () => 0));
        Assert.Throws<ArgumentException>(() => clock.Add(new StageTiming("Git", 1)));
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(999, "999")]
    [InlineData(1_214, "1 214")]
    [InlineData(31_000_000, "31 000 000")]
    public void StageTimesGroupThousandsWithASpace(long milliseconds, string expected) =>
        Assert.Equal(expected, CheckPipeline.Milliseconds(milliseconds));

    /// <summary>A clock that moves only when told: one tick per millisecond.</summary>
    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        private long _ticks;

        public override long TimestampFrequency => 1_000;

        public override DateTimeOffset GetUtcNow() => _now;

        public override long GetTimestamp() => _ticks;

        public bool Advance(long milliseconds)
        {
            _ticks += milliseconds;
            _now = _now.AddMilliseconds(milliseconds);
            return true;
        }
    }
}
