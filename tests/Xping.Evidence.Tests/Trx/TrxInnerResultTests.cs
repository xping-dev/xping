// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Evidence.Tests.Trx;

/// <summary>Inner results, and why none is read as a retry (Spec 021 §7).</summary>
public sealed class TrxInnerResultTests
{
    [Fact]
    public async Task AParentIsNotAnExecution()
    {
        TestSession session = await TrxSamples.SessionAsync("generic/inner.trx");

        Assert.Empty(TrxSamples.Named(session, "Nested"));
        Assert.Empty(TrxSamples.Named(session, "Nested (outer)"));
        Assert.Empty(TrxSamples.Named(session, "Rows"));
        Assert.Equal(10, session.Executions.Count);

        // A leaf without a testId takes the nearest parent's.
        Assert.Equal("Acme.Shop.Tests.InnerTests.Nested", Assert.Single(TrxSamples.Named(session, "Nested (1)")).Identity.FullyQualifiedName);
        Assert.Equal("Expected 2 but was 3.", Assert.Single(TrxSamples.Named(session, "Nested (2)")).Failure!.Message);
    }

    [Fact]
    public async Task InnerResultsWithoutARetryMarkerAreNeverRetries()
    {
        ImportResult result = await TrxSamples.ImportAsync("generic/inner.trx");

        IReadOnlyList<TestExecution> retried = TrxSamples.Named(result.Sessions[0], "Retried");
        Assert.Equal(2, retried.Count);
        Assert.All(retried, e => Assert.Equal((1, AttemptOrigin.Initial), (e.Attempt.Number, e.Attempt.Origin)));
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.CaseIdUnsafe && d.Message.StartsWith("Acme.Shop.Tests.InnerTests.Retried:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DataRowsAreNeverRetries()
    {
        ImportResult result = await TrxSamples.ImportAsync("generic/inner.trx");

        IReadOnlyList<TestExecution> rows = TrxSamples.Named(result.Sessions[0], "Rows (1)");
        Assert.Equal(2, rows.Count);
        Assert.All(rows, e => Assert.Equal(1, e.Attempt.Number));
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.CaseIdUnsafe && d.Message.StartsWith("Acme.Shop.Tests.InnerTests.Rows:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TopLevelResultsAreNeverRetries()
    {
        ImportResult result = await TrxSamples.ImportAsync("generic/inner.trx");

        IReadOnlyList<TestExecution> twice = TrxSamples.Named(result.Sessions[0], "Twice");
        Assert.Equal([(1, TestOutcome.Failed), (1, TestOutcome.Passed)], twice.Select(e => (e.Attempt.Number, e.Outcome)));
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.CaseIdUnsafe && d.Message.StartsWith("Acme.Shop.Tests.InnerTests.Twice:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task VSTestWritesMSTestsFoldedRowsAsTopLevelResults()
    {
        TestSession session = await TrxSamples.SessionAsync("vstest-mstest4/cart.trx");

        // One testId, three results, each its own case.
        Assert.Equal(
            ["fqn:Acme.Shop.Tests.CartTests.FoldedRows#1", "fqn:Acme.Shop.Tests.CartTests.FoldedRows#2", "fqn:Acme.Shop.Tests.CartTests.FoldedRows#3"],
            session.Executions.Where(e => e.Identity.FullyQualifiedName == "Acme.Shop.Tests.CartTests.FoldedRows").Select(e => e.Identity.Key).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("vstest-nunit4/cart.trx")]
    [InlineData("vstest-mstest4/cart.trx")]
    public async Task VSTestKeepsOnlyARetriedTestsLastAttempt(string report)
    {
        TestSession session = await TrxSamples.SessionAsync(report);

        TestExecution retried = Assert.Single(TrxSamples.Named(session, "FailsOnceThenPasses"));
        Assert.Equal((TestOutcome.Passed, 1), (retried.Outcome, retried.Attempt.Number));
    }
}
