// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;

namespace Xping.Session.Tests.Identity;

/// <summary>The run-level case resolution (Spec 002 §7) as <see cref="TestSessionBuilder.Build"/> runs it.</summary>
public sealed class CaseResolutionTests
{
    private const string Class = "Acme.Shop.Tests.ParamTests";

    [Fact]
    public void AnyUnsafeCaseDemotesTheWholeMethod()
    {
        TestSessionBuilder builder = Session(
            Case("Strings", "Strings(value: \"a\")"),
            Case("Strings", "Strings(value: \"pppppppppp\"···)"),
            Case("Strings", "Strings(value: \"b\")"),
            Case("Other", "Other(value: \"a\")"));

        TestSession session = builder.Build();

        Assert.Equal(
            ["fqn:" + Class + ".Strings", "fqn:" + Class + ".Strings", "fqn:" + Class + ".Strings", "fqn:" + Class + ".Other#\"a\""],
            session.Executions.Select(e => e.Identity.Key));
        Assert.All(session.Executions.Take(3), e =>
        {
            Assert.Null(e.Identity.CaseId);
            Assert.Null(e.Identity.CaseIdSource);
            Assert.Null(e.Identity.Indistinct);
        });

        IdentityNote note = Assert.Single(builder.IdentityNotes);
        Assert.Equal(new IdentityNote("fqn:" + Class + ".Strings", Class + ".Strings", IdentityNoteReason.Truncated, "Strings(value: \"pppppppppp\"···)"), note);

        // Each §5.3 reason demotes alike, an unparsable list included (it has no case ID at all).
        Assert.Equal(IdentityNoteReason.TypeNameOnly, Assert.Single(Session(Case("C", "C (1)"), Case("C", "C (Acme.Shop.Customer)")).IdentityNotesAfterBuild()).Reason);
        TestSessionBuilder unparsable = Session(Case("S", "S(1, \"a)"), Case("S", "S(2, \"b\")"));
        Assert.Equal(IdentityNoteReason.Unparsable, Assert.Single(unparsable.IdentityNotesAfterBuild()).Reason);
        Assert.All(unparsable.Build().Executions, e => Assert.Equal("fqn:" + Class + ".S", e.Identity.Key));
    }

    [Fact]
    public void AProducerTypeNameOnlyArgumentDemotesTheMethod()
    {
        TestSessionBuilder builder = Session(
            Produced("Customers", new object()),
            Produced("Customers", 7));

        TestSession session = builder.Build();

        Assert.All(session.Executions, e =>
        {
            Assert.Equal("fqn:" + Class + ".Customers", e.Identity.Key);
            Assert.Null(e.Identity.CaseIdSource);
        });
        Assert.Equal(IdentityNoteReason.TypeNameOnly, Assert.Single(builder.IdentityNotes).Reason);
    }

    [Fact]
    public void ABuiltSessionCarriesNoUnsafeReason()
    {
        TestIdentity identity = new TestIdentityBuilder()
            .WithFullyQualifiedName(Class + ".Strings")
            .WithDisplayNameCase("Strings(value: \"pppp\"···)")
            .Build();
        Assert.Equal(CaseIdUnsafeReason.Truncated, identity.CaseIdUnsafe);

        TestSession session = new TestSessionBuilder()
            .AddExecution(new TestExecutionBuilder().WithIdentity(identity).Build())
            .AddExecution(Case("Plain", "Plain"))
            .Build();

        Assert.All(session.Executions, e => Assert.Null(e.Identity.CaseIdUnsafe));

        string json = SessionDocument.Write(session);
        Assert.DoesNotContain("unsafe", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("truncated", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TwoCasesThatPrintAlikeCollideAndDemoteTheMethod()
    {
        // MSTest in de-DE: (1.5, 2) and (1, 5.2) both print "(1,5,2)".
        TestSessionBuilder builder = Session(
            Case("Doubles", "Doubles (1,5,2)"),
            Case("Doubles", "Doubles (1,5,2)"),
            Case("Doubles", "Doubles (3)"));

        TestSession session = builder.Build();

        Assert.All(session.Executions, e =>
        {
            Assert.Equal("fqn:" + Class + ".Doubles", e.Identity.Key);
            Assert.Null(e.Identity.Indistinct);
        });
        Assert.Equal(IdentityNoteReason.Collision, Assert.Single(builder.IdentityNotes).Reason);
    }

    [Fact]
    public void RetriesOfOneCaseAreNotACollision()
    {
        TestSessionBuilder builder = Session(
            Case("Doubles", "Doubles (1.5)", attempt: 1, AttemptOrigin.Initial),
            Case("Doubles", "Doubles (1.5)", attempt: 2, AttemptOrigin.FrameworkRetry),
            Case("Doubles", "Doubles (1.5)", attempt: 3, AttemptOrigin.XpingRerun),
            Case("Plain", "Plain", attempt: 1, AttemptOrigin.Initial),
            Case("Plain", "Plain", attempt: 2, AttemptOrigin.FrameworkRetry));

        TestSession session = builder.Build();

        Assert.Empty(builder.IdentityNotes);
        Assert.All(session.Executions.Take(3), e => Assert.Equal("fqn:" + Class + ".Doubles#1.5", e.Identity.Key));
        Assert.All(session.Executions, e => Assert.Null(e.Identity.Indistinct));
    }

    [Fact]
    public void CustomNamedCasesSharingAKeyAreIndistinct()
    {
        // MSTest DataRow(…, DisplayName = …) through TRX: the method is the bare TestMethod name.
        TestSessionBuilder builder = Session(
            Case("Prices", "Cheap item"),
            Case("Prices", "Dear item"),
            Case("Plain", "Plain"));

        TestSession session = builder.Build();

        Assert.Equal([true, true, null], session.Executions.Select(e => e.Identity.Indistinct));
        Assert.All(session.Executions, e => Assert.Null(e.Identity.CaseId));
        Assert.Equal(new IdentityNote("fqn:" + Class + ".Prices", Class + ".Prices", IdentityNoteReason.Indistinct, "Cheap item"), Assert.Single(builder.IdentityNotes));

        // An indistinct execution claims no history, so it implies no alias either.
        TestIdentity fingerprinted = new TestIdentityBuilder().WithFullyQualifiedName(Class + ".Prices").WithFingerprint("pin").Build();
        TestSession pinned = new TestSessionBuilder()
            .AddExecution(new TestExecutionBuilder().WithIdentity(fingerprinted).Build())
            .AddExecution(new TestExecutionBuilder().WithIdentity(fingerprinted).Build())
            .Build();
        Assert.All(pinned.Executions, e => Assert.True(e.Identity.Indistinct));
        Assert.Null(IdentityAliases.Of(pinned.Executions[0].Identity));
        Assert.Empty(IdentityAliases.Collect([[pinned]]));
    }

    [Fact]
    public void AnUnsafeCaseDoesNotHideABareCollision()
    {
        // "Smile :)" ends in an unbalanced list, so it is unparsable and keys bare like the others.
        TestExecution smile = Case("Prices", "Smile :)");
        Assert.Equal(CaseIdUnsafeReason.Unparsable, smile.Identity.CaseIdUnsafe);
        Assert.Equal("fqn:" + Class + ".Prices", smile.Identity.Key);

        TestSessionBuilder builder = Session(
            Case("Prices", "Cheap item"),
            Case("Prices", "Dear item"),
            smile);

        TestSession session = builder.Build();

        Assert.All(session.Executions, e => Assert.True(e.Identity.Indistinct));
        Assert.Equal(new IdentityNote("fqn:" + Class + ".Prices", Class + ".Prices", IdentityNoteReason.Indistinct, "Cheap item"), Assert.Single(builder.IdentityNotes));
    }

    [Fact]
    public void OneTestRunForTwoTargetsIsNotACollision()
    {
        TestSessionBuilder builder = Session(
            Case("Doubles", "Doubles (1.5)", target: "net8.0"),
            Case("Doubles", "Doubles (1.5)", target: "net10.0"),
            Case("Plain", "Plain", target: "net8.0"),
            Case("Plain", "Plain", target: "net10.0"));

        TestSession session = builder.Build();

        Assert.Empty(builder.IdentityNotes);
        Assert.Equal("fqn:" + Class + ".Doubles#1.5", session.Executions[0].Identity.Key);
        Assert.All(session.Executions, e => Assert.Null(e.Identity.Indistinct));

        // An absent target is one more value, not a wildcard.
        TestSessionBuilder mixed = Session(Case("Plain", "Plain", target: "net8.0"), Case("Plain", "Plain"));
        Assert.Empty(mixed.IdentityNotesAfterBuild());
    }

    [Fact]
    public void TwoProjectsWithTheSameNameInOneFileAreNotACollision()
    {
        TestSessionBuilder builder = Session(
            Case("Doubles", "Doubles (1.5)", assembly: "Shop.Tests"),
            Case("Doubles", "Doubles (1.5)", assembly: "Shop.Api.Tests"),
            Case("Plain", "Plain", assembly: "Shop.Tests"),
            Case("Plain", "Plain", assembly: "Shop.Api.Tests"));

        TestSession session = builder.Build();

        Assert.Empty(builder.IdentityNotes);
        Assert.Equal("fqn:" + Class + ".Doubles#1.5", session.Executions[1].Identity.Key);
        Assert.All(session.Executions, e => Assert.Null(e.Identity.Indistinct));
    }

    [Fact]
    public void ASessionReadFromDiskIsNotResolvedAgain()
    {
        // Two first attempts of one case key and one execution of a truncated case: a builder
        // would demote both methods. The stored keys win.
        const string json = """
            {
              "schemaVersion": "1.0",
              "producer": { "name": "xping-import-trx", "version": "1.0.0" },
              "sessionId": "3f2b8c1e-6d4a-4e7b-9a10-2c5d8e9f0a11",
              "state": "complete",
              "executions": [
                { "identity": { "key": "fqn:A.B.M#1", "keyKind": "fqn", "fullyQualifiedName": "A.B.M", "caseId": "1", "caseIdSource": "displayName" }, "attempt": { "number": 1, "origin": "initial" }, "outcome": "passed" },
                { "identity": { "key": "fqn:A.B.M#1", "keyKind": "fqn", "fullyQualifiedName": "A.B.M", "caseId": "1", "caseIdSource": "displayName" }, "attempt": { "number": 1, "origin": "initial" }, "outcome": "failed" },
                { "identity": { "key": "fqn:A.B.N#\"pp\"···", "keyKind": "fqn", "fullyQualifiedName": "A.B.N", "caseId": "\"pp\"···", "caseIdSource": "displayName", "displayName": "N(\"pp\"···)" }, "attempt": { "number": 1, "origin": "initial" }, "outcome": "passed" }
              ]
            }
            """;

        TestSession session = SessionDocument.Read(json).Session;

        Assert.Equal(["fqn:A.B.M#1", "fqn:A.B.M#1", "fqn:A.B.N#\"pp\"···"], session.Executions.Select(e => e.Identity.Key));
        Assert.All(session.Executions, e =>
        {
            Assert.NotNull(e.Identity.CaseId);
            Assert.Null(e.Identity.CaseIdUnsafe);
            Assert.Null(e.Identity.Indistinct);
        });
        Assert.Equal(session.Executions, SessionDocument.Read(SessionDocument.Write(session)).Session.Executions);
    }

    [Fact]
    public void TheMethodKeyIsTheKeyBeforeItsFirstUnescapedCaseSeparator()
    {
        Assert.Equal("fqn:A.M", IdentityKeys.MethodKey("fqn:A.M#1,\"#\""));
        Assert.Equal(@"fp:x\#y@C", IdentityKeys.MethodKey(@"fp:x\#y@C#2"));
        Assert.Equal(@"fqn:A.M\\", IdentityKeys.MethodKey(@"fqn:A.M\\#1"));
        Assert.Equal("fqn:A.M", IdentityKeys.MethodKey("fqn:A.M"));
    }

    private static TestSessionBuilder Session(params TestExecution[] executions) =>
        new TestSessionBuilder().AddExecutions(executions);

    private static TestExecution Case(
        string method,
        string displayName,
        int attempt = 1,
        AttemptOrigin origin = AttemptOrigin.Initial,
        string? target = null,
        string? assembly = null) =>
        new TestExecutionBuilder()
            .WithIdentity(new TestIdentityBuilder()
                .WithFullyQualifiedName(Class + "." + method)
                .WithDisplayName(displayName)
                .WithDisplayNameCase(displayName)
                .WithAssembly(assembly)
                .Build())
            .WithTarget(target)
            .WithAttempt(attempt, origin)
            .Build();

    private static TestExecution Produced(string method, params object?[] arguments) =>
        new TestExecutionBuilder()
            .WithIdentity(new TestIdentityBuilder()
                .WithFullyQualifiedName(Class + "." + method)
                .WithCaseArguments(arguments)
                .Build())
            .Build();
}

internal static class SessionBuilderExtensions
{
    public static IReadOnlyList<IdentityNote> IdentityNotesAfterBuild(this TestSessionBuilder builder)
    {
        builder.Build();
        return builder.IdentityNotes;
    }
}
