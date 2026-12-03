// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Evidence.Results;
using Xping.Session.Models.Executions;

namespace Xping.Evidence.Tests.Results;

/// <summary>Attempt numbering within groups (Spec 020 §7.3, §11).</summary>
public sealed class AttemptsTests
{
    [Fact]
    public void AttemptsAreNumberedFromOneWithinEachGroupInOrder()
    {
        IReadOnlyList<Attempt> attempts = Attempts.Number(["a", "b", "a", "a", "b", "c"]);

        Assert.Equal(
            [(1, AttemptOrigin.Initial), (1, AttemptOrigin.Initial), (2, AttemptOrigin.FrameworkRetry), (3, AttemptOrigin.FrameworkRetry), (2, AttemptOrigin.FrameworkRetry), (1, AttemptOrigin.Initial)],
            attempts.Select(a => (a.Number, a.Origin)));
        Assert.All(attempts, a => Assert.Null(a.RetryAttribute));
    }

    [Fact]
    public void GroupsCompareWithTheComparerGiven() =>
        Assert.Equal([1, 2], Attempts.Number(["A", "a"], StringComparer.OrdinalIgnoreCase).Select(a => a.Number));

    [Fact]
    public void NoItemsGiveNoAttempts() => Assert.Empty(Attempts.Number(Array.Empty<string>()));
}
