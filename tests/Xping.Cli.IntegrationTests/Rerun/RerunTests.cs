// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Executions;

namespace Xping.Cli.IntegrationTests.Rerun;

/// <summary>Spec 081 §13: plans run against a real test project.</summary>
public sealed class RerunTests(RerunSample sample) : IClassFixture<RerunSample>
{
    private TestExecution Failed(string runName) =>
        Assert.Single(sample.FirstRun, e => e.Outcome == TestOutcome.Failed && e.Identity.FullyQualifiedName == runName);

    [Theory]
    [InlineData("Acme.Shop.Tests.CartTests.TotalIsWrong")]
    [InlineData("Acme.Shop.Tests.CartTests+Discounts.AppliesVoucher")]
    public async Task AFailingXunitTestIsReRunAlone(string runName)
    {
        TestExecution failed = Failed(runName);

        IReadOnlyList<RerunResult> ran = await sample.RerunAsync(failed);

        TestExecution again = Assert.Single(ran.SelectMany(r => r.Executions));
        Assert.Equal(TestOutcome.Failed, again.Outcome);
        Assert.Equal(
            (failed.Identity.Key, failed.Identity.Assembly, failed.Target),
            (again.Identity.Key, again.Identity.Assembly, again.Target));
    }

    [Fact]
    public async Task AFailingTheoryCaseReRunsItsMethod()
    {
        TestExecution failed = Failed("Acme.Shop.Tests.CartTests.Rounds");

        IReadOnlyList<RerunResult> ran = await sample.RerunAsync(failed);

        TestExecution[] again = [.. ran.SelectMany(r => r.Executions)];
        Assert.Equal(2, again.Length);
        Assert.All(again, e => Assert.Equal(failed.Identity.FullyQualifiedName, e.Identity.FullyQualifiedName));
        Assert.Equal(TestOutcome.Failed, Assert.Single(again, e => e.Identity.Key == failed.Identity.Key).Outcome);
    }

    [Fact]
    public async Task TheOtherFrameworksInvocationRunsNothing()
    {
        RerunResult other = (await sample.RerunAsync(Failed("Acme.Shop.Tests.CartTests.TotalIsWrong")))[0];

        Assert.Contains("--report-trx", other.Invocation.Argv);
        Assert.True(other.ExitCode == 5, other.Output);
        Assert.Empty(other.Executions);
    }
}
