// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Executions;

namespace Xping.Session.Tests.Models;

public class FailureSiteExtensionsTests
{
    [Theory]
    [InlineData(FailureSite.TestSetup)]
    [InlineData(FailureSite.TestTeardown)]
    [InlineData(FailureSite.FixtureSetup)]
    [InlineData(FailureSite.FixtureTeardown)]
    [InlineData(FailureSite.AssemblySetup)]
    [InlineData(FailureSite.AssemblyTeardown)]
    public void IsLifecycle_SharedLifecycleCode_ReturnsTrue(FailureSite site)
    {
        Assert.True(site.IsLifecycle());
    }

    [Fact]
    public void IsLifecycle_TestBody_ReturnsFalse()
    {
        Assert.False(FailureSite.TestBody.IsLifecycle());
    }

    /// <summary>
    /// Pins the classification of every declared member, so adding a site forces a decision rather
    /// than inheriting one by omission — the same guard <see cref="TestOutcomeExtensionsTests"/> keeps
    /// over <see cref="TestOutcome"/>.
    /// </summary>
    [Fact]
    public void IsLifecycle_EveryDeclaredSite_IsClassifiedDeliberately()
    {
        var expected = new Dictionary<FailureSite, bool>
        {
            [FailureSite.TestBody] = false,
            [FailureSite.TestSetup] = true,
            [FailureSite.TestTeardown] = true,
            [FailureSite.FixtureSetup] = true,
            [FailureSite.FixtureTeardown] = true,
            [FailureSite.AssemblySetup] = true,
            [FailureSite.AssemblyTeardown] = true,
        };

        var declared = Enum.GetValues<FailureSite>();

        Assert.Equal(expected.Count, declared.Length);

        foreach (FailureSite site in declared)
        {
            Assert.True(expected.ContainsKey(site), $"FailureSite.{site} has no expected classification.");
            Assert.Equal(expected[site], site.IsLifecycle());
        }
    }
}
