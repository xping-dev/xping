// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rerun;
using Xping.Session.Models.Executions;

namespace Xping.Core.Tests.Rerun;

public sealed class RerunTestTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(null, false)]
    public void ATestHoldsItsExecutionsIdentity(bool? indistinct, bool expected)
    {
        TestExecution execution = new()
        {
            Identity = new TestIdentity
            {
                Key = "k",
                KeyKind = IdentityKeyKind.Fqn,
                FullyQualifiedName = "N.Base.M",
                ConcreteClass = "N.C",
                DisplayName = "M(1)",
                Source = new SourceLocation { File = "tests/C.cs", Line = 3 },
                Indistinct = indistinct,
            },
            Attempt = new Attempt { Number = 1, Origin = AttemptOrigin.Initial },
            Outcome = TestOutcome.Failed,
        };

        Assert.Equal(new RerunTest("k", "N.Base.M", "N.C", "M(1)", "tests/C.cs", expected), RerunTest.From(execution));
    }
}
