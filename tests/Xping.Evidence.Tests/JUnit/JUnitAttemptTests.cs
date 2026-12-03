// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Evidence.Tests.JUnit;

/// <summary>Retries inside a testcase, repeated testcases and attempt numbers (Spec 020 §7).</summary>
public sealed class JUnitAttemptTests
{
    [Fact]
    public async Task RepeatedTestcasesAreAttemptsInFileOrder()
    {
        TestSession session = await JUnitSamples.SessionAsync("generic/gitlab.xml");

        IReadOnlyList<TestExecution> payment = JUnitSamples.Named(session, "retries the payment");
        Assert.Equal(
            [(1, AttemptOrigin.Initial, TestOutcome.Failed), (2, AttemptOrigin.FrameworkRetry, TestOutcome.Passed)],
            payment.Select(e => (e.Attempt.Number, e.Attempt.Origin, e.Outcome)));
        Assert.Equal(payment[0].Identity.Key, payment[1].Identity.Key);
    }

    [Fact]
    public async Task TheSameNameInTwoSuitesIsNeverARetry()
    {
        foreach ((string report, string displayName, string runName) in new[]
        {
            ("generic/gitlab.xml", "renders v1.2 header", "web.renders v1.2 header"),
            ("generic/jest-titles.xml", "utils formats", "utils formats.utils formats"),
        })
        {
            ImportResult result = await JUnitSamples.ImportAsync(report);

            IReadOnlyList<TestExecution> twice = JUnitSamples.Named(Assert.Single(result.Sessions), displayName);
            Assert.Equal(2, twice.Count);
            Assert.All(twice, e => Assert.Equal((1, AttemptOrigin.Initial, true), (e.Attempt.Number, e.Attempt.Origin, e.Identity.Indistinct)));
            Assert.Single(result.Diagnostics, d => d.Code == DiagnosticCodes.CaseIdUnsafe && d.Message.StartsWith(runName + ":", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task TwoTargetsInOneFileAreNotRetries()
    {
        ImportResult result = await JUnitSamples.ImportAsync("generic/two-targets.xml");

        IReadOnlyList<TestExecution> adds = JUnitSamples.Named(Assert.Single(result.Sessions), "Acme.Shop.Tests.CartTests.AddsAnItem");
        Assert.Equal(["net8.0", "net10.0"], adds.Select(e => e.Target));
        Assert.All(adds, e => Assert.Equal((1, AttemptOrigin.Initial, (bool?)null), (e.Attempt.Number, e.Attempt.Origin, e.Identity.Indistinct)));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == DiagnosticCodes.CaseIdUnsafe);
    }

    [Fact]
    public async Task TheFirstAttemptIsInitialAndLaterOnesFrameworkRetries()
    {
        TestSession session = await JUnitSamples.SessionAsync("generic/gitlab.xml");

        Assert.All(session.Executions, e =>
        {
            Assert.Equal(e.Attempt.Number == 1 ? AttemptOrigin.Initial : AttemptOrigin.FrameworkRetry, e.Attempt.Origin);
            Assert.Null(e.Attempt.RetryAttribute);
        });
    }

    [Fact]
    public async Task EachMtpRetryReportIsItsOwnSessionOfFirstAttempts()
    {
        // MTP's retry writes one report per attempt; joining them is Spec 023's and Spec 080's job.
        TestSession first = await JUnitSamples.SessionAsync("xunit/v3-retry-1.xml");
        TestSession second = await JUnitSamples.SessionAsync("xunit/v3-retry-2.xml");

        Assert.Equal(8, first.Executions.Count);
        Assert.Equal(3, second.Executions.Count);
        Assert.All(first.Executions.Concat(second.Executions), e => Assert.Equal(1, e.Attempt.Number));
        Assert.Equal(TestOutcome.Failed, Assert.Single(JUnitSamples.Named(first, "Acme.Shop.Tests.CartTests.FailsOnceThenPasses")).Outcome);
        Assert.Equal(TestOutcome.Passed, Assert.Single(JUnitSamples.Named(second, "Acme.Shop.Tests.CartTests.FailsOnceThenPasses")).Outcome);
        Assert.NotEqual(first.SessionId, second.SessionId);
    }

    [Fact]
    public async Task FlakyFailuresComeBeforeTheFinalPass()
    {
        TestSession session = await JUnitSamples.SessionAsync("surefire/cart.xml");

        IReadOnlyList<TestExecution> flaky = JUnitSamples.Named(session, "failsOnceThenPasses");
        Assert.Equal(
            [(1, AttemptOrigin.Initial, TestOutcome.Failed), (2, AttemptOrigin.FrameworkRetry, TestOutcome.Passed)],
            flaky.Select(e => (e.Attempt.Number, e.Attempt.Origin, e.Outcome)));

        // The retry element's fields, and its trace from the stackTrace child.
        Failure failure = flaky[0].Failure!;
        Assert.Equal(("org.opentest4j.AssertionFailedError", "First attempt fails."), (failure.ExceptionType, failure.Message));
        Assert.StartsWith("org.opentest4j.AssertionFailedError: First attempt fails.", failure.StackTrace, StringComparison.Ordinal);
        Assert.Null(flaky[1].Failure);
    }

    [Fact]
    public async Task RerunFailuresComeAfterTheFirstFailure()
    {
        TestSession session = await JUnitSamples.SessionAsync("surefire/cart.xml");

        foreach (string name in new[] { "totalIncludesTax", "throwsUnexpectedly" })
        {
            IReadOnlyList<TestExecution> runs = JUnitSamples.Named(session, name);
            Assert.Equal([1, 2, 3], runs.Select(e => e.Attempt.Number));
            Assert.All(runs, e => Assert.Equal(TestOutcome.Failed, e.Outcome));

            // The same failure each time signs alike.
            Assert.Single(runs.Select(e => e.Failure!.Signature!.Hash).Distinct());
        }
    }

    [Fact]
    public async Task ASkippedTestcaseIsOneSkippedAttempt()
    {
        TestSession session = await JUnitSamples.SessionAsync("surefire/cart.xml");

        Assert.Equal(TestOutcome.Skipped, Assert.Single(JUnitSamples.Named(session, "appliesADiscount")).Outcome);
    }

    [Fact]
    public async Task GradlesRepeatedTestcasesAreAttempts()
    {
        TestSession session = await JUnitSamples.SessionAsync("gradle/cart.xml");

        Assert.Equal([TestOutcome.Failed, TestOutcome.Passed], JUnitSamples.Named(session, "failsOnceThenPasses()").Select(e => e.Outcome));
        Assert.Equal(3, JUnitSamples.Named(session, "totalIncludesTax()").Count);
    }

    [Fact]
    public async Task ARunFollowedByItsRetryDidNotPass()
    {
        TestSession session = await JUnitSamples.SessionAsync("pytest/rerunfailures.xml");

        // pytest-rerunfailures writes the runs it re-ran as empty testcases.
        IReadOnlyList<TestExecution> flaky = JUnitSamples.Named(session, "test_fails_once_then_passes");
        Assert.Equal([TestOutcome.Failed, TestOutcome.Passed], flaky.Select(e => e.Outcome));
        Assert.Null(flaky[0].Failure);

        Assert.Equal(
            [TestOutcome.Failed, TestOutcome.Failed, TestOutcome.Failed],
            JUnitSamples.Named(session, "test_total").Select(e => e.Outcome));
    }

    [Fact]
    public async Task InADotNetSuiteTwoCasesPrintedAlikeBothPass()
    {
        // VSTest's JUnit logger cuts two long cases to one display name in one suite.
        string path = Xping.Testing.RepositoryPaths.Combine("samples", "identity", "xunit-v3", "vstest-junit.xml");
        ImportResult result = await JUnitSamples.Importer.ImportAsync(path, JUnitSamples.Context(), TestContext.Current.CancellationToken);

        IReadOnlyList<TestExecution> alike = [.. Assert.Single(result.Sessions).Executions.Where(e => e.Identity.DisplayName!.StartsWith("LongTails(", StringComparison.Ordinal))];
        Assert.True(alike.Count >= 2);
        Assert.All(alike, e => Assert.Equal(TestOutcome.Passed, e.Outcome));
    }
}
