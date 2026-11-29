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

    // -----------------------------------------------------------------------
    // Of
    // -----------------------------------------------------------------------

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
        // Analysis output has to be byte-identical across runs, and a test host is free to interleave
        // two projects differently each time. Execution order would leak that into the report.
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
        // An unattributable run is reported as covering nothing rather than guessed at: it cannot be
        // scoped to, and inventing a name for it would put another suite's history in its report.
        TestSession session = Session(Execution("A", string.Empty));

        Assert.Empty(SessionAssemblies.Of(session));
    }

    [Fact]
    public void OfTreatsANullSessionAsCoveringNothing() =>
        Assert.Empty(SessionAssemblies.Of((TestSession?)null));

    [Fact]
    public void OfTreatsNullExecutionsAsCoveringNothing() =>
        Assert.Empty(SessionAssemblies.Of((IReadOnlyCollection<TestExecution>?)null));

    // -----------------------------------------------------------------------
    // Covers
    // -----------------------------------------------------------------------

    [Fact]
    public void CoversFindsAnAssemblyThatIsNotTheFirstOneNamed()
    {
        TestSession session = Session(
            Execution("A", "Alpha.Tests"),
            Execution("B", "Beta.Tests"));

        Assert.True(SessionAssemblies.Covers(session, "Beta.Tests"));
        Assert.False(SessionAssemblies.Covers(session, "Gamma.Tests"));
    }

    [Fact]
    public void CoversIsCaseSensitive()
    {
        TestSession session = Session(Execution("A", "Alpha.Tests"));

        Assert.False(SessionAssemblies.Covers(session, "alpha.tests"));
    }

    // -----------------------------------------------------------------------
    // Project
    // -----------------------------------------------------------------------

    [Fact]
    public void ProjectKeepsOnlyTheRequestedAssemblysExecutions()
    {
        TestSession session = Session(
            Execution("A", "Alpha.Tests"),
            Execution("B", "Beta.Tests"),
            Execution("C", "Alpha.Tests"));

        TestSession projected = Assert.IsType<TestSession>(
            SessionAssemblies.Project(session, "Alpha.Tests"));

        Assert.Equal(2, projected.Executions.Count);
        Assert.All(projected.Executions, e => Assert.Equal("Alpha.Tests", e.Identity.Assembly));
    }

    [Fact]
    public void ProjectReturnsNullWhenTheRunNeverTouchedTheAssembly()
    {
        // Null distinguishes "not part of this assembly's history" from "a run of it that executed
        // nothing". The first must not occupy a window slot; the second is a real, if empty, run.
        TestSession session = Session(Execution("A", "Alpha.Tests"));

        Assert.Null(SessionAssemblies.Project(session, "Beta.Tests"));
    }

    [Fact]
    public void ProjectCarriesTheFieldsAScopedReportStillReads()
    {
        TestSession session = Session(
            Execution("A", "Alpha.Tests"),
            Execution("B", "Beta.Tests"));

        TestSession projected = Assert.IsType<TestSession>(
            SessionAssemblies.Project(session, "Alpha.Tests"));

        // SessionId and StartedAt keep a projection sorting and de-duplicating as the run it came
        // from.
        Assert.Equal(session with { Executions = projected.Executions }, projected);
    }

    [Fact]
    public void ProjectPreservesTheProducerThatRecordedTheRun()
    {
        // A projection must not relabel a session recorded by an older SDK with the reader's version.
        TestSession session = Session(Execution("A", "Alpha.Tests"), Execution("B", "Beta.Tests")) with
        {
            Producer = new SessionProducer(SessionProducer.SdkDotnet, "0.0.1-ancient"),
        };

        TestSession projected = Assert.IsType<TestSession>(
            SessionAssemblies.Project(session, "Alpha.Tests"));

        Assert.Equal(new SessionProducer(SessionProducer.SdkDotnet, "0.0.1-ancient"), projected.Producer);
    }

    // -----------------------------------------------------------------------
    // Excluding
    // -----------------------------------------------------------------------

    [Fact]
    public void ExcludingKeepsEveryOtherAssemblysExecutions()
    {
        TestSession session = Session(
            Execution("A", "Alpha.Tests"),
            Execution("B", "Beta.Tests"),
            Execution("C", "Gamma.Tests"));

        TestSession remaining = Assert.IsType<TestSession>(
            SessionAssemblies.Excluding(session, "Beta.Tests"));

        Assert.Equal(["Alpha.Tests", "Gamma.Tests"], SessionAssemblies.Of(remaining));
    }

    [Fact]
    public void ExcludingReturnsNullWhenTheRunRecordedNothingElse()
    {
        // Null is the signal to delete the run outright: there is no history left to keep.
        TestSession session = Session(
            Execution("A", "Alpha.Tests"),
            Execution("B", "Alpha.Tests"));

        Assert.Null(SessionAssemblies.Excluding(session, "Alpha.Tests"));
    }

    [Fact]
    public void ExcludingIsTheComplementOfProject()
    {
        TestSession session = Session(
            Execution("A", "Alpha.Tests"),
            Execution("B", "Beta.Tests"),
            Execution("C", "Alpha.Tests"));

        TestSession kept = Assert.IsType<TestSession>(
            SessionAssemblies.Project(session, "Alpha.Tests"));
        TestSession dropped = Assert.IsType<TestSession>(
            SessionAssemblies.Excluding(session, "Alpha.Tests"));

        // Between them they account for the whole run and share nothing.
        Assert.Equal(
            session.Executions.Count, kept.Executions.Count + dropped.Executions.Count);
        Assert.Empty(kept.Executions.Intersect(dropped.Executions));
    }

    [Fact]
    public void ExcludingPreservesTheRunItStrips()
    {
        TestSession session = Session(
            Execution("A", "Alpha.Tests"),
            Execution("B", "Beta.Tests"));

        TestSession remaining = Assert.IsType<TestSession>(
            SessionAssemblies.Excluding(session, "Alpha.Tests"));

        // The run is the same run — it merely records less. Its id and timing have to survive or the
        // rewritten file would land under a different name than the one it replaced.
        Assert.Equal(session.SessionId, remaining.SessionId);
        Assert.Equal(session.StartedAt, remaining.StartedAt);
        Assert.Equal(session.Producer, remaining.Producer);
    }

    [Theory]
    [InlineData(null, "Alpha.Tests")]
    [InlineData("session", "")]
    [InlineData("session", null)]
    public void NeitherFilterAcceptsAMissingSessionOrAssembly(string? which, string? assembly)
    {
        // An empty assembly is not a name, it is the absence of one — matching executions against it
        // would gather up every unattributable run under a scope nobody asked for.
        TestSession? session = which == null ? null : Session(Execution("A", "Alpha.Tests"));

        Assert.Null(SessionAssemblies.Project(session, assembly!));
        Assert.Null(SessionAssemblies.Excluding(session, assembly!));
        Assert.False(SessionAssemblies.Covers(session, assembly!));
    }

    [Fact]
    public void ProjectReturnsTheSessionItselfWhenItCoversNothingElse()
    {
        // The common case is a single-project `dotnet test`, which should not pay for a copy.
        TestSession session = Session(
            Execution("A", "Alpha.Tests"),
            Execution("B", "Alpha.Tests"));

        Assert.Same(session, SessionAssemblies.Project(session, "Alpha.Tests"));
    }

}
