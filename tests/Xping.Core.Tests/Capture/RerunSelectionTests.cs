// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Capture;
using Xping.Core.Rerun;
using Xping.Core.Tests.Rules;
using Xping.Session.Models.Executions;

using static Xping.Core.Tests.Rules.FailureTriage.Xp005;

namespace Xping.Core.Tests.Capture;

public sealed class RerunSelectionTests
{
    private const string Template = "run --only {fqn} --results {results}";

    private static IReadOnlyList<FailedTest> Failed(params TestExecution[] executions) =>
        RerunSelection.FailedTests(TestRules.Run(Initial(executions)));

    private static RerunPlan Plan(IReadOnlyList<RerunTest> tests) =>
        RerunPlanner.Plan(new RerunRequest(["run"], tests, "/r", "", DotnetTestMode.VSTest, Template));

    private static TestExecution Named(string fqn, TestOutcome outcome, string? target = "net8.0", string? assembly = "Shop.Tests") =>
        Exec(outcome, fqn: fqn, target: target, assembly: assembly);

    [Fact]
    public void TestsThatFailedLastAreSelected()
    {
        IReadOnlyList<FailedTest> failed = Failed(
            Named("A.T.Fails", TestOutcome.Failed),
            Named("A.T.Passes", TestOutcome.Passed),
            Exec(TestOutcome.Passed, fqn: "A.T.Rescued"),
            Exec(TestOutcome.Failed, AttemptOrigin.FrameworkRetry, 2, fqn: "A.T.Rescued"));

        Assert.Equal(["fqn:A.T.Fails", "fqn:A.T.Rescued"], failed.Select(t => t.Key));
    }

    [Fact]
    public void AFrameworkRescueIsNotSelected() =>
        Assert.Empty(Failed(Exec(TestOutcome.Failed), Exec(TestOutcome.Passed, AttemptOrigin.FrameworkRetry, 2)));

    [Fact]
    public void TimeoutsAreSelected() =>
        Assert.Single(Failed(Exec(TestOutcome.Timeout)));

    [Fact]
    public void IndistinctTestsGoToThePlanFlagged()
    {
        IReadOnlyList<FailedTest> failed = Failed(Exec(TestOutcome.Failed, indistinct: true), Named("A.T.Other", TestOutcome.Failed));

        RerunTest flagged = Assert.Single(RerunSelection.RerunTests(failed), t => t.Indistinct);
        Assert.Equal(Exec(TestOutcome.Failed).Identity.Key, flagged.Key);

        CaptureChoice choice = RerunSelection.Choose(failed, Plan, maxTests: 10);
        Assert.Equal(RerunSkipReason.Indistinct, Assert.Single(choice.Skipped).Reason);
        Assert.Equal(["fqn:A.T.Other"], choice.SelectedKeys);
    }

    [Fact]
    public void SkippedTestsDontUseUpTheCap()
    {
        IReadOnlyList<FailedTest> failed = Failed(
            Named("A.T.A", TestOutcome.Failed) with { Identity = Named("A.T.A", TestOutcome.Failed).Identity with { Indistinct = true } },
            Named("A.T.B", TestOutcome.Failed));

        CaptureChoice choice = RerunSelection.Choose(failed, Plan, maxTests: 1);

        Assert.Equal(["fqn:A.T.B"], choice.SelectedKeys);
        Assert.Empty(choice.Capped);
    }

    [Fact]
    public void TheCapTakesKeysInOrdinalOrder()
    {
        IReadOnlyList<FailedTest> failed = Failed(
            Named("A.T.c", TestOutcome.Failed), Named("A.T.B", TestOutcome.Failed), Named("A.T.a", TestOutcome.Failed));

        CaptureChoice choice = RerunSelection.Choose(failed, Plan, maxTests: 2);

        Assert.Equal(["fqn:A.T.B", "fqn:A.T.a"], choice.SelectedKeys);
        Assert.Equal(["fqn:A.T.c"], choice.Capped);
    }

    [Fact]
    public void OneKeyInTwoTargetsIsOneRerunTestAndTwoSelections()
    {
        IReadOnlyList<FailedTest> failed = Failed(Named("A.T.X", TestOutcome.Failed, "net8.0"), Named("A.T.X", TestOutcome.Failed, "net10.0"));

        Assert.Single(RerunSelection.RerunTests(failed));
        CaptureChoice choice = RerunSelection.Choose(failed, Plan, maxTests: 1);
        Assert.Equal(2, choice.Selected.Count);
        Assert.Equal(["net10.0", "net8.0"], choice.Selected.Select(t => t.Target).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AZeroCapSelectsNothing() =>
        Assert.Empty(RerunSelection.Choose(Failed(Exec(TestOutcome.Failed)), Plan, maxTests: 0).Selected);
}
