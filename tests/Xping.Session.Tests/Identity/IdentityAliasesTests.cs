// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;

namespace Xping.Session.Tests.Identity;

public sealed class IdentityAliasesTests
{
    [Fact]
    public void AFingerprintedRunAliasesItsFqnKey()
    {
        Assert.Equal(("fqn:Shop.CartTests.Adds", "fp:pin"), IdentityAliases.Of(Identity("Shop.CartTests.Adds", "pin")));
        Assert.Equal(("fqn:Shop.CartTests.Adds#1,\"a\"", "fp:pin#1,\"a\""), IdentityAliases.Of(Identity("Shop.CartTests.Adds", "pin", caseId: "1,\"a\"")));
        Assert.Equal(
            ("fqn:Shop.SqlCartTests.Adds", "fp:pin@Shop.SqlCartTests"),
            IdentityAliases.Of(Identity("Shop.CartTestsBase.Adds", "pin", "Shop.SqlCartTests")));
        Assert.Null(IdentityAliases.Of(Identity("Shop.CartTests.Adds")));

        IdentityAlias alias = Assert.Single(IdentityAliases.Collect(
        [
            Session(Identity("Shop.CartTests.Adds")),
            Session(Identity("Shop.CartTests.Adds")),
            Session(Identity("Shop.CartTests.Adds", "pin")),
            Session(Identity("Shop.CartTests.Adds", "pin")),
        ]));

        Assert.Equal(new IdentityAlias("fqn:Shop.CartTests.Adds", "fp:pin", FirstSeen: 2), alias);
    }

    [Fact]
    public void AnAmbiguousAliasIsNotApplied()
    {
        // Two fingerprinted tests swap names: each old name now maps to two fingerprint keys.
        IReadOnlyList<IdentityAlias> aliases = IdentityAliases.Collect(
        [
            Session(Identity("Shop.T.X", "one"), Identity("Shop.T.Y", "two")),
            Session(Identity("Shop.T.Y", "one"), Identity("Shop.T.X", "two")),
            Session(Identity("Shop.T.Z", "three")),
        ]);

        Assert.Equal([new IdentityAlias("fqn:Shop.T.Z", "fp:three", 2)], aliases);

        // Only the name repeats: a fingerprinted test is deleted and a new one takes its name.
        // Each fingerprint key comes from one FQN key, so only the name check catches this.
        aliases = IdentityAliases.Collect(
        [
            Session(Identity("Shop.T.X", "one")),
            Session(Identity("Shop.T.X", "two"), Identity("Shop.T.Z", "three")),
        ]);

        Assert.Equal([new IdentityAlias("fqn:Shop.T.Z", "fp:three", 1)], aliases);
    }

    [Fact]
    public void AnAliasCoversOnlyRunsRecordedBeforeIt()
    {
        IdentityAlias alias = new("fqn:A.B", "fp:pin", FirstSeen: 3);

        Assert.True(alias.Covers(0));
        Assert.True(alias.Covers(2));
        Assert.False(alias.Covers(3));
        Assert.False(alias.Covers(4));
    }

    [Fact]
    public void ACopiedFingerprintMakesTheAliasAmbiguous()
    {
        // Two projects, so the session builder doesn't mark the shared key indistinct (§7), which
        // would hide the alias for another reason.
        IReadOnlyList<IdentityAlias> aliases = IdentityAliases.Collect(
        [
            Session(Identity("Shop.T.A", assembly: "One"), Identity("Shop.T.B", assembly: "Two")),
            Session(Identity("Shop.T.A", "pin", assembly: "One"), Identity("Shop.T.B", "pin", assembly: "Two")),
        ]);

        Assert.Empty(aliases);
    }

    [Fact]
    public void TheFixtureHistoryYieldsOneAliasForItsFqnRuns()
    {
        string[] files = [.. Directory.GetFiles(Path.Combine(IdentitySamples.Directory, "history"), "*.json").Order(StringComparer.Ordinal)];
        TestSession[] sessions = [.. files.Select(f => SessionDocument.Read(File.ReadAllText(f)).Session)];
        Assert.Equal(6, sessions.Length);

        IdentityAlias alias = Assert.Single(IdentityAliases.Collect(sessions));

        Assert.Equal("fqn:Acme.Shop.Tests.CartTests.AddsItem", alias.From);
        Assert.Equal("fp:3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93", alias.To);
        int[] fqnRuns = [.. Enumerable.Range(0, sessions.Length).Where(i => sessions[i].Executions.Any(e => e.Identity.Key == alias.From))];
        Assert.Equal([0, 1, 2, 3, 4], fqnRuns);
        Assert.All(fqnRuns, i => Assert.True(alias.Covers(i)));
        Assert.False(alias.Covers(5));
    }

    private static TestIdentity Identity(string fullyQualifiedName, string? fingerprint = null, string? concreteClass = null, string? caseId = null, string? assembly = null) =>
        new TestIdentityBuilder()
            .WithFullyQualifiedName(fullyQualifiedName)
            .WithFingerprint(fingerprint)
            .WithConcreteClass(concreteClass)
            .WithCaseId(caseId, CaseIdSource.Producer)
            .WithAssembly(assembly)
            .Build();

    private static TestSession Session(params TestIdentity[] identities)
    {
        TestSessionBuilder builder = new();
        foreach (TestIdentity identity in identities)
            builder.AddExecution(new TestExecutionBuilder().WithIdentity(identity).Build());
        return builder.Build();
    }
}
