// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;
using Xping.Session.Store;

namespace Xping.Session.Tests.Store;

public sealed class SessionAssembliesTests
{
    private static TestExecution Execution(string name, string assembly) =>
        new TestExecutionBuilder()
            .WithIdentity(new TestIdentityBuilder()
                .WithFingerprint($"fingerprint-{name}")
                .WithFullyQualifiedName($"{assembly}.SampleTests.{name}")
                .WithAssembly(assembly)
                .Build())
            .WithOutcome(TestOutcome.Passed)
            .Build();

    private static TestSession Session(params TestExecution[] executions) =>
        new TestSessionBuilder()
            .WithSessionId(Guid.NewGuid())
            .WithStartedAt(new DateTime(2026, 8, 1, 9, 0, 0, DateTimeKind.Utc))
            .WithEndedAt(new DateTime(2026, 8, 1, 9, 5, 0, DateTimeKind.Utc))
            .WithRun(new RunContext { Provider = CiProvider.GitHub, Branch = "main" })
            .AddExecutions(executions)
            .Build();

    [Fact]
    public void OfReturnsEveryAssemblyARunCovered()
    {
        TestSession session = Session(
            Execution("A", "Beta.Tests"),
            Execution("B", "Alpha.Tests"),
            Execution("C", "Beta.Tests"));

        Assert.Equal(["Alpha.Tests", "Beta.Tests"], SessionAssemblies.Of(session));
    }

    [Fact]
    public void OfOrdersOrdinallyRatherThanByFirstAppearance()
    {
        // A test host is free to interleave two projects differently each time; execution order
        // would leak that into the file name.
        TestSession session = Session(
            Execution("A", "Zeta.Tests"),
            Execution("B", "Alpha.Tests"));

        Assert.Equal(["Alpha.Tests", "Zeta.Tests"], SessionAssemblies.Of(session));
    }

    [Fact]
    public void OfIgnoresExecutionsThatNameNoAssembly()
    {
        TestSession session = Session(
            Execution("A", string.Empty),
            Execution("B", "Alpha.Tests"));

        Assert.Equal(["Alpha.Tests"], SessionAssemblies.Of(session));
    }

    [Fact]
    public void OfReturnsNothingForARunThatNamedNoAssemblyAtAll()
    {
        // An unattributable run is reported as covering nothing rather than guessed at: inventing a
        // name for it would count it against another suite's retention.
        TestSession session = Session(Execution("A", string.Empty));

        Assert.Empty(SessionAssemblies.Of(session));
    }

    [Fact]
    public void OfTreatsANullSessionAsCoveringNothing() =>
        Assert.Empty(SessionAssemblies.Of((TestSession?)null));

    [Fact]
    public void OfTreatsNullExecutionsAsCoveringNothing() =>
        Assert.Empty(SessionAssemblies.Of((IReadOnlyCollection<TestExecution>?)null));
}
