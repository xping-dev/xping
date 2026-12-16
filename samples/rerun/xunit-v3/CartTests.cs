// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Acme.Shop.Tests;

/// <summary>Fails on purpose: Spec 081's integration tests re-run its failed tests.</summary>
public sealed class CartTests
{
    [Fact]
    public void AddsItem() => Assert.Equal(2, 1 + 1);

    [Fact]
    public void TotalIsWrong() => Assert.Equal(42, 41);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Rounds(int quantity) => Assert.Equal(1, quantity);

    public sealed class Discounts
    {
        [Fact]
        public void AppliesVoucher() => Assert.Equal(10, 9);
    }
}
