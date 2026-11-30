// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules;

namespace Xping.Core.Tests.Rules;

public sealed class PolicyLevelsTests
{
    [Theory]
    [InlineData(PolicyLevel.Off, null, PolicyLevel.Off)]
    [InlineData(PolicyLevel.Info, null, PolicyLevel.Info)]
    [InlineData(PolicyLevel.Warn, null, PolicyLevel.Warn)]
    [InlineData(PolicyLevel.Block, null, PolicyLevel.Block)]
    [InlineData(PolicyLevel.Off, PolicyLevel.Info, PolicyLevel.Off)]
    [InlineData(PolicyLevel.Info, PolicyLevel.Info, PolicyLevel.Info)]
    [InlineData(PolicyLevel.Warn, PolicyLevel.Info, PolicyLevel.Info)]
    [InlineData(PolicyLevel.Block, PolicyLevel.Info, PolicyLevel.Info)]
    [InlineData(PolicyLevel.Off, PolicyLevel.Warn, PolicyLevel.Off)]
    [InlineData(PolicyLevel.Info, PolicyLevel.Warn, PolicyLevel.Info)]
    [InlineData(PolicyLevel.Warn, PolicyLevel.Warn, PolicyLevel.Warn)]
    [InlineData(PolicyLevel.Block, PolicyLevel.Warn, PolicyLevel.Warn)]
    public void ACeilingOnlyLowers(PolicyLevel level, PolicyLevel? ceiling, PolicyLevel expected) =>
        Assert.Equal(expected, PolicyLevels.ApplyCeiling(level, ceiling));

    [Theory]
    [InlineData(PolicyLevel.Off)]
    [InlineData(PolicyLevel.Block)]
    public void ACeilingIsInfoOrWarn(PolicyLevel ceiling) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PolicyLevels.ApplyCeiling(PolicyLevel.Warn, ceiling));
}
