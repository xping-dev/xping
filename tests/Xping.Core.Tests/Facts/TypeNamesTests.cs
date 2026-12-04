// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Core.Tests.Facts;

public sealed class TypeNamesTests
{
    [Theory]
    [InlineData("FeeCalculator", "FeeCalculator", true)]
    [InlineData("IFeeCalculator", "FeeCalculator", true)]
    [InlineData("FeeCalculator", "IFeeCalculator", true)]
    [InlineData("IRepository<Order>", "Repository<Order>", true)]
    [InlineData("Repository<Order>", "IRepository<Order>", true)]
    [InlineData("IRepository<Order>", "Repository<Invoice>", false)]
    [InlineData("IFeeCalculatorRepository", "FeeCalculator", false)]
    [InlineData("FeeCalculator", "IFeeCalculatorRepository", false)]
    [InlineData("FeeCalculator", "Calculator", false)]
    [InlineData("IIFeeCalculator", "FeeCalculator", false)]
    [InlineData("feeCalculator", "FeeCalculator", false)]
    public void TypeNamesMatchExactlyOrWithAnInterfacePrefix(string a, string b, bool matches)
    {
        Assert.Equal(matches, TypeNames.Matches(a, b));
        Assert.Equal(matches, TypeNames.Matches(b, a));
    }

    [Theory]
    [InlineData("Repository<Order>", "Repository")]
    [InlineData("IDictionary<string,List<Order>>", "IDictionary")]
    [InlineData("FeeCalculator", "FeeCalculator")]
    [InlineData("TRule", "TRule")]
    public void WithoutTypeArgumentsKeepsTheTextBeforeTheFirstAngleBracket(string type, string expected) =>
        Assert.Equal(expected, TypeNames.WithoutTypeArguments(type));
}
