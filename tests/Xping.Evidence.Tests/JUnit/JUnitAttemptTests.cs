// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Evidence.Tests.JUnit;

/// <summary>Repeated testcases and attempt numbers (Spec 020 §7.2, §7.3).</summary>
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
}
