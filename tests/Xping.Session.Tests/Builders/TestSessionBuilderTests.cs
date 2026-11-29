// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;
using Xping.Shared;

namespace Xping.Session.Tests.Builders;

public sealed class TestSessionBuilderTests
{
    [Fact]
    public void ASessionDefaultsToACompleteRunByThisLibraryWithNothingElseKnown()
    {
        TestSession session = new TestSessionBuilder().Build();

        Assert.Equal(new SessionProducer("xping-session", XpingVersion.Current), session.Producer);
        Assert.Equal(SessionSchema.Current, session.SchemaVersion);
        Assert.Equal(TestSessionState.Complete, session.State);
        Assert.NotEqual(Guid.Empty, session.SessionId);
        Assert.Null(session.StartedAt);
        Assert.Null(session.EndedAt);
        Assert.Null(session.Run);
        Assert.Null(session.Environment);
        Assert.Empty(session.Executions);
    }

    [Fact]
    public void AnEmptySessionIdIsRefused() =>
        Assert.Throws<ArgumentException>(() => new TestSessionBuilder().WithSessionId(Guid.Empty));

    [Fact]
    public void ABuiltSessionDoesNotChangeWhenTheBuilderDoes()
    {
        TestExecution execution = new TestExecutionBuilder()
            .WithIdentity(new TestIdentityBuilder().WithFullyQualifiedName("A.B").Build())
            .Build();
        var builder = new TestSessionBuilder().AddExecution(execution);

        TestSession first = builder.Build();
        builder.AddExecution(execution);

        Assert.Single(first.Executions);
        Assert.Equal(2, builder.Build().Executions.Count);
    }
}
