// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Core.Tests.Facts;

public sealed class ExpectedValuesTests
{
    [Theory]
    [InlineData("42.50", "42.5")]
    [InlineData("42.5", "42.5")]
    [InlineData("40.00", "40")]
    [InlineData("5.", "5")]
    [InlineData(".5", "0.5")]
    [InlineData("1_000", "1000")]
    [InlineData("0x10", "16")]
    [InlineData("0XFF", "255")]
    [InlineData("0b101", "5")]
    [InlineData("0b_1010", "10")]
    [InlineData("+1", "1")]
    [InlineData("-0", "0")]
    [InlineData("-0.0", "0")]
    [InlineData("-2.50", "-2.5")]
    [InlineData("1e3", "1000")]
    [InlineData("1.5E-2", "0.015")]
    [InlineData("2.5e+1", "25")]
    [InlineData("1e300", "1e300")]
    [InlineData("1e-300", "1e-300")]
    [InlineData("0.5e-2147483648", "5e-2147483649")]
    [InlineData("10e2147483647", "1e2147483648")]
    [InlineData("0.001", "0.001")]
    [InlineData("007", "7")]
    [InlineData("abc", "abc")]
    [InlineData("", "")]
    [InlineData(".", ".")]
    [InlineData("1e", "1e")]
    [InlineData("0xZZ", "0xZZ")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("12\n", "12\n")]
    [InlineData("0x10\n", "0x10\n")]
    public void NumbersNormalize(string literal, string canonical) =>
        Assert.Equal(canonical, ExpectedValues.Number(literal));

    [Fact]
    public void StringsNormalizeByValue()
    {
        // C# "a\\b" and @"a\b" decode to the same value; so do Python 'abc' and "abc".
        Assert.Equal("\"a\\\\b\"", ExpectedValues.String("a\\b"));
        Assert.Equal(ExpectedValues.String("abc"), ExpectedValues.String("ab" + "c"));

        // An escaped quote and a control character.
        Assert.Equal("\"say \\\"hi\\\"\\n\\u0001\"", ExpectedValues.String("say \"hi\"\n\u0001"));
        Assert.Equal("\"it's\"", ExpectedValues.String("it's"));
    }

    [Fact]
    public void ACharIsNotAString()
    {
        Assert.Equal("'a'", ExpectedValues.Char("a"));
        Assert.Equal("'\\''", ExpectedValues.Char("'"));
        Assert.NotEqual(ExpectedValues.String("a"), ExpectedValues.Char("a"));
    }
}
