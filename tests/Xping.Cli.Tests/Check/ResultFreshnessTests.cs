// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Check;
using Xping.Core.Diagnostics;
using Xping.Core.Rules.Inputs;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Cli.Tests.Check;

/// <summary>Spec 039 §6: results that predate the changes (XPD054).</summary>
public sealed class ResultFreshnessTests
{
    private const string CartTests = "tests/Shop.Tests/CartTests.cs";
    private const string OrderTests = "tests/Orders.Tests/OrderTests.cs";
    private const string Cart = "src/Shop/Cart.cs";

    private static readonly DateTime T0 = new(2026, 12, 2, 13, 0, 0, DateTimeKind.Utc);

    private static TestSession Session(DateTime? ended, params string[] files)
    {
        TestSessionBuilder builder = new TestSessionBuilder().WithStartedAt(ended?.AddMinutes(-1)).WithEndedAt(ended);
        int n = 0;
        foreach (string file in files)
        {
            TestIdentity identity = new TestIdentityBuilder()
                .WithFullyQualifiedName($"Tests.T{n++}.Run")
                .WithSource(file)
                .Build();
            builder.AddExecution(new TestExecutionBuilder().WithIdentity(identity).WithOutcome(TestOutcome.Passed).Build());
        }

        return builder.Build();
    }

    private static TestSession Untimed() => new TestSessionBuilder().Build();

    private static TestRun Run(params TestSession[] sessions) => new(sessions, []);

    private static ChangedFileTime Test(string path, DateTime modified) => new(path, true, new DateTimeOffset(modified));

    private static ChangedFileTime Production(string path, DateTime modified) => new(path, false, new DateTimeOffset(modified));

    private static Diagnostic Stale(FreshnessResult result) =>
        Assert.IsType<FreshnessResult.Stale>(result).Diagnostic;

    [Fact]
    public void AnEditAfterTheOldestEndWarns()
    {
        FreshnessResult result = ResultFreshness.Check(Run(Session(T0, CartTests)), [Test(CartTests, T0.AddMinutes(5))]);

        Diagnostic diagnostic = Stale(result);
        Assert.Equal(DiagnosticCodes.ResultsPredateChanges, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
    }

    [Fact]
    public void AnEditBeforeTheOldestEndIsFresh()
    {
        FreshnessResult result = ResultFreshness.Check(
            Run(Session(T0, CartTests), Session(T0.AddMinutes(10), OrderTests)),
            [Test(CartTests, T0.AddMinutes(-1)), Production(Cart, T0.AddMinutes(-2))]);

        Assert.Equal(FreshnessResult.Fresh, result);
    }

    [Fact]
    public void AnEditBetweenTheOldestAndNewestEndIsStale()
    {
        // The production edit may be built into either project: the older session still has the old code.
        FreshnessResult result = ResultFreshness.Check(
            Run(Session(T0, CartTests), Session(T0.AddMinutes(10), OrderTests)),
            [Production(Cart, T0.AddMinutes(5))]);

        Assert.Contains("`src/Shop/Cart.cs`", Stale(result).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ARerunOfAnotherProjectDoesNotHideAStaleTest()
    {
        FreshnessResult result = ResultFreshness.Check(
            Run(Session(T0, CartTests), Session(T0.AddMinutes(10), OrderTests)),
            [Test(CartTests, T0.AddMinutes(5))]);

        Assert.Contains("`tests/Shop.Tests/CartTests.cs`", Stale(result).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ARerunOfTheTestsOwnProjectMakesItFresh()
    {
        // The other project's session is older, but it never ran this file.
        FreshnessResult result = ResultFreshness.Check(
            Run(Session(T0, OrderTests), Session(T0.AddMinutes(10), CartTests)),
            [Test(CartTests, T0.AddMinutes(5))]);

        Assert.Equal(FreshnessResult.Fresh, result);
    }

    [Fact]
    public void ARerunOfOneTargetDoesNotHideTheOther()
    {
        // dotnet test -f net9.0 re-ran one target; the net8.0 session still holds the old code.
        FreshnessResult result = ResultFreshness.Check(
            Run(Session(T0, CartTests), Session(T0.AddMinutes(10), CartTests)),
            [Test(CartTests, T0.AddMinutes(5))]);

        Assert.Contains("2026-12-02T13:00:00Z", Stale(result).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AProductionEditIsComparedWithTheOldestEnd()
    {
        TestRun run = Run(Session(T0.AddMinutes(10), CartTests), Session(T0, OrderTests));

        Assert.Equal(FreshnessResult.Fresh, ResultFreshness.Check(run, [Production(Cart, T0.AddSeconds(-1))]));
        Assert.Contains(
            "covers it ended (2026-12-02T13:00:00Z)",
            Stale(ResultFreshness.Check(run, [Production(Cart, T0.AddSeconds(1))])).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void NoSessionTimeIsNoTimes()
    {
        FreshnessResult result = ResultFreshness.Check(Run(Untimed()), [Test(CartTests, T0)]);

        Assert.Equal(FreshnessResult.NoTimes, result);
    }

    [Fact]
    public void NoResultsMeansNoWarning()
    {
        Assert.Equal(FreshnessResult.Fresh, ResultFreshness.Check(TestRun.Empty, [Test(CartTests, T0)]));
    }

    [Fact]
    public void TheMessageNamesTheNewestStaleFile()
    {
        // OrderTests' own project re-ran after its edit: fresh, newer than every stale edit, and neither named nor counted.
        TestRun run = Run(Session(T0, CartTests), Session(T0.AddMinutes(30), OrderTests));
        ChangedFileTime[] edits =
        [
            Test(CartTests, T0.AddMinutes(5)),
            Production(Cart, T0.AddMinutes(8)),
            Production("src/Shop/Price.cs", T0.AddMinutes(2)),
            Test(OrderTests, T0.AddMinutes(20)),
        ];

        Diagnostic diagnostic = Stale(ResultFreshness.Check(run, edits));

        Assert.Equal(
            "Results predate your changes: `src/Shop/Cart.cs` (and 2 other files) changed after the test run that covers it ended (2026-12-02T13:00:00Z). Re-run the tests, then check again.",
            diagnostic.Message);
    }
}
