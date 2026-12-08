// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Results;

namespace Xping.Core.Tests.Results;

/// <summary>The 30 s budget and the stage targets (Spec 038 §7).</summary>
public sealed class CheckBudgetTests
{
    [Fact]
    public void TheBudgetTargetsSumTo27Seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(27), CheckBudget.Targets.Values.Aggregate(TimeSpan.Zero, (sum, target) => sum + target));
        Assert.Equal(TimeSpan.FromSeconds(30), CheckBudget.Total);
    }

    [Fact]
    public void ProviderAndPolicyHaveNoTarget()
    {
        Assert.False(CheckBudget.Targets.ContainsKey(CheckStages.Provider));
        Assert.False(CheckBudget.Targets.ContainsKey(CheckStages.Policy));
        Assert.All(CheckBudget.Targets.Keys, stage => Assert.Contains(stage, CheckStages.Order));
    }
}
