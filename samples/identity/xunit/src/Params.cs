// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System;
using System.Collections.Generic;
using Xunit;

namespace Acme.Shop.Tests
{
    public class ParamTests
    {
        [Theory]
        [InlineData(1)]
        [InlineData(-3)]
        public void Ints(int value) { _ = value; }

        [Theory]
        [InlineData(10.5)]
        [InlineData(0.1)]
        [InlineData(1e20)]
        [InlineData(-0.0)]
        [InlineData(double.NaN)]
        public void Doubles(double value) { _ = value; }

        public static IEnumerable<object[]> DecimalData => new[] { new object[] { 10.5m } };

        [Theory]
        [MemberData(nameof(DecimalData))]
        public void Decimals(decimal value) { _ = value; }

#if XUNITV3
        [Theory]
        [InlineData("10.5")]
        public void DecimalFromString(decimal value) { _ = value; }
#endif

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Bools(bool value) { _ = value; }

        [Theory]
        [InlineData(null)]
        public void Nulls(string? value) { _ = value; }

        [Theory]
        [InlineData('a')]
        public void Chars(char value) { _ = value; }

        [Theory]
        [InlineData("hello world")]
        [InlineData("say \"hi\"")]
        [InlineData("a,b")]
        [InlineData("x)y")]
        [InlineData("")]
        [InlineData(Consts.Long300)]
        [InlineData("line1\nline2")]
        public void Strings(string value) { _ = value; }

        [Theory]
        [InlineData(Consts.LongTailX)]
        [InlineData(Consts.LongTailY)]
        public void LongTails(string value) { _ = value; }

        [Theory]
        [InlineData(Color.Red)]
        public void Enums(Color value) { _ = value; }

        public static TheoryData<int[]> ArrayData => new TheoryData<int[]> { Consts.Ints3, Consts.Ints30 };

        [Theory]
        [MemberData(nameof(ArrayData))]
        public void Arrays(int[] value) { _ = value; }

        [Theory]
        [InlineData(new[] { 1, 2, 3 })]
        public void ArraysInline(int[] value) { _ = value; }

        public static TheoryData<DateTime> DateData => new TheoryData<DateTime> { Consts.Date };

        [Theory]
        [MemberData(nameof(DateData))]
        public void Dates(DateTime value) { _ = value; }

        public static TheoryData<Guid> GuidData => new TheoryData<Guid> { Consts.Id };

        [Theory]
        [MemberData(nameof(GuidData))]
        public void Guids(Guid value) { _ = value; }

        public static IEnumerable<object[]> CustomerData => new[]
        {
            new object[] { new Customer() },
            new object[] { new CustomerWithToString() },
        };

        [Theory]
        [MemberData(nameof(CustomerData))]
        public void Customers(object value) { _ = value; }

        [Theory]
        [InlineData(1, "two", 3.5)]
        public void Multi(int a, string b, double c) { _ = a; _ = b; _ = c; }

        [Theory]
        [InlineData(1)]
        [InlineData("s")]
        [InlineData(1.5)]
        public void GenericMethod<T>(T value) { _ = value; }
    }
}
