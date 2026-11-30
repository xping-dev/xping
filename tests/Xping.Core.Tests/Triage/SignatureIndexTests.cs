// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Triage.Indexes;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Core.Tests.Triage;

public sealed class SignatureIndexTests
{
    private static TestExecution Failing(string name, string message, FailureSignature? stored = null)
    {
        TestExecution execution = TestSessionFactory.Execution(
            name, TestOutcome.Failed, exceptionType: "System.Exception", errorMessage: message,
            stackTrace: "   at MyApp.Orders.Place()");

        return stored is null ? execution : execution with { Failure = execution.Failure! with { Signature = stored } };
    }

    private static FailureSignature Stored(string hash, SignatureDialect dialect = SignatureDialect.DotNet, int version = 1) =>
        new() { Version = version, Hash = hash, Dialect = dialect, Quality = SignatureQuality.Full };

    private static SignatureIndex Index(params TestExecution[] executions) =>
        SignatureIndex.Build(TestSessionFactory.Window(TestSessionFactory.Session(0, executions)));

    [Fact]
    public void FailuresAreGroupedByTheStoredSignatureNotByTheirText()
    {
        // Two different messages, one stored hash: the producer's value wins, and nothing is
        // recomputed when it is read.
        SignatureIndex index = Index(
            Failing("Alpha", "connection refused", Stored("00000000000000aa")),
            Failing("Beta", "disk full", Stored("00000000000000aa")));

        string key = Assert.Single(index.Keys);
        Assert.Equal(["fp:Alpha", "fp:Beta"], index.GroupFor(key)!.Fingerprints);
        Assert.Equal("00000000000000aa", index.GroupFor(key)!.Signature.Hash);
    }

    [Fact]
    public void TheSameHashInAnotherDialectOrVersionIsAnotherSignature()
    {
        SignatureIndex index = Index(
            Failing("Alpha", "boom", Stored("00000000000000aa")),
            Failing("Beta", "boom", Stored("00000000000000aa", SignatureDialect.Jvm)),
            Failing("Gamma", "boom", Stored("00000000000000aa", version: 2)));

        Assert.Equal(3, index.Keys.Count);
    }

    [Fact]
    public void UnsignedFailuresOfTwoTestsNeverGroup()
    {
        TestExecution blank = TestSessionFactory.Execution("Alpha", TestOutcome.Failed);
        Assert.Null(blank.Failure?.Signature);

        SignatureIndex index = Index(blank, TestSessionFactory.Execution("Beta", TestOutcome.Failed));

        Assert.Equal(2, index.Keys.Count);
        Assert.All(index.Keys, k => Assert.True(index.GroupFor(k)!.Signature.Unavailable));
    }

    [Fact]
    public void AFailureWithTextButNoStoredSignatureIsUnsigned()
    {
        // A producer that stored no signature is not second-guessed.
        TestExecution execution = Failing("Alpha", "boom");
        execution = execution with { Failure = execution.Failure! with { Signature = null } };

        SignatureIndex index = Index(execution);

        Assert.True(index.GroupFor(Assert.Single(index.Keys))!.Signature.Unavailable);
    }

    [Fact]
    public void AWhitespaceExceptionTypeIsShownAsAbsent()
    {
        TestExecution execution = Failing("Alpha", "boom", Stored("00000000000000aa"));
        execution = execution with { Failure = execution.Failure! with { ExceptionType = "  " } };

        SignatureIndex index = Index(execution);

        Assert.Null(index.GroupFor(Assert.Single(index.Keys))!.Signature.ExceptionType);
    }

    [Fact]
    public void TheReadablePartsComeWithTheStoredSignature()
    {
        SignatureIndex index = Index(Failing("Alpha", "Watchdog (126 ms) fired"));

        TriageSignature signature = index.GroupFor(Assert.Single(index.Keys))!.Signature;
        Assert.Equal("watchdog (<num> ms) fired", signature.NormalisedMessage);
        Assert.Equal(["MyApp.Orders.Place()"], signature.Frames);
        Assert.False(signature.Degraded);
    }
}
