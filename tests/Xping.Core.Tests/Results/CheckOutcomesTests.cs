// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Tests.Findings;

namespace Xping.Core.Tests.Results;

public sealed class CheckOutcomesTests
{
    [Fact]
    public void OutcomeIsBlockWhenAnyFindingBlocks() =>
        Assert.Equal(CheckOutcome.Block, Outcome(PolicyLevel.Info, PolicyLevel.Block, PolicyLevel.Warn));

    [Fact]
    public void OutcomeIsWarnWhenTheHighestLevelIsWarn() =>
        Assert.Equal(CheckOutcome.Warn, Outcome(PolicyLevel.Info, PolicyLevel.Warn));

    [Fact]
    public void OnlyInfoFindingsPass()
    {
        Assert.Equal(CheckOutcome.Pass, Outcome(PolicyLevel.Info, PolicyLevel.Info));
        Assert.Equal(CheckOutcome.Pass, Outcome());
    }

    [Fact]
    public void FailingTestsAloneArePass()
    {
        Finding failure = FindingSamples.ResultsFinding(FindingSamples.Execution("fqn:Shop.Tests.CartTests.AddsItem"));

        CheckResult result = Build([new ResolvedFinding(failure, PolicyLevel.Info)]);

        Assert.Equal(CheckOutcome.Pass, result.Outcome);
        Assert.Equal(ExitCodes.Success, result.ExitCode);
        Assert.Single(result.Findings);
    }

    [Fact]
    public void SuppressedFindingsNeverCount()
    {
        var suppression = new ReportedSuppression(
            SuppressionSource.Inline, [RuleIds.PipelineWeakened], "Temporary.", ".github/workflows/ci.yml", 3);
        Finding blocking = FindingSamples.FileFinding(RuleIds.PipelineWeakened, ".github/workflows/ci.yml");

        CheckResult result = Build([new ResolvedFinding(blocking, PolicyLevel.Block, suppression)]);

        Assert.Equal(CheckOutcome.Pass, result.Outcome);
        Assert.Equal(ExitCodes.Success, result.ExitCode);
        Assert.Empty(result.Findings);
        Assert.Single(result.Suppressed);
        Assert.Equal(CheckOutcome.Pass, CheckOutcomes.From(result.Suppressed));
    }

    [Theory]
    [InlineData(CheckOutcome.Pass, null, ExitCodes.Success)]
    [InlineData(CheckOutcome.Warn, null, ExitCodes.Success)]
    [InlineData(CheckOutcome.Block, null, ExitCodes.Blocked)]
    [InlineData(CheckOutcome.Error, ExitCodes.InputError, ExitCodes.InputError)]
    [InlineData(CheckOutcome.Error, ExitCodes.InternalError, ExitCodes.InternalError)]
    public void TheExitCodeFollowsTheOutcome(CheckOutcome outcome, int? errorCode, int expected) =>
        Assert.Equal(expected, CheckOutcomes.ExitCode(outcome, errorCode));

    [Theory]
    [InlineData(CheckOutcome.Error, null)]
    [InlineData(CheckOutcome.Error, ExitCodes.Blocked)]
    [InlineData(CheckOutcome.Error, ExitCodes.Success)]
    [InlineData(CheckOutcome.Error, ExitCodes.UsageError)]
    [InlineData(CheckOutcome.Pass, ExitCodes.InputError)]
    public void AnExitCodeThatDoesNotFitTheOutcomeIsRefused(CheckOutcome outcome, int? errorCode) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => CheckOutcomes.ExitCode(outcome, errorCode));

    private static CheckOutcome Outcome(params PolicyLevel[] levels) =>
        Build(
            [
                .. levels.Select((level, index) => new ResolvedFinding(
                    FindingSamples.FileFinding(RuleIds.PipelineWeakened, $"ci/{index}.yml"), level)),
            ]).Outcome;

    private static CheckResult Build(IReadOnlyList<ResolvedFinding> findings) =>
        CheckResults.Build(
            CheckMode.Ci,
            CheckInputs.Empty,
            new PolicySummary(Authorship.Human, AppliedPolicy.Base, []),
            findings,
            Array.Empty<Diagnostic>(),
            timing: null,
            ProducerInfo.Xping("0.0.0"),
            MessageScrubber.PatternsOnly);
}
