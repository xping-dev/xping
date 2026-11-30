// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Acme.Shop.Tests
{
    public class ParamTests
    {
        [TestCase(1)]
        [TestCase(-3)]
        public void Ints(int value) { _ = value; }

        [TestCase(10.5)]
        [TestCase(0.1)]
        [TestCase(1e20)]
        [TestCase(-0.0)]
        [TestCase(double.NaN)]
        public void Doubles(double value) { _ = value; }

        public static IEnumerable<object[]> DecimalData => new[] { new object[] { 10.5m } };

        [TestCaseSource(nameof(DecimalData))]
        public void Decimals(decimal value) { _ = value; }

        [TestCase("10.5")]
        public void DecimalFromString(decimal value) { _ = value; }

        [TestCase(true)]
        [TestCase(false)]
        public void Bools(bool value) { _ = value; }

        [TestCase(null)]
        public void Nulls(string? value) { _ = value; }

        [TestCase('a')]
        public void Chars(char value) { _ = value; }

        [TestCase("hello world")]
        [TestCase("say \"hi\"")]
        [TestCase("a,b")]
        [TestCase("x)y")]
        [TestCase("")]
        [TestCase(Consts.Long300)]
        [TestCase("line1\nline2")]
        public void Strings(string value) { _ = value; }

        [TestCase(Consts.LongTailX)]
        [TestCase(Consts.LongTailY)]
        public void LongTails(string value) { _ = value; }

        [TestCase(Color.Red)]
        public void Enums(Color value) { _ = value; }

        public static IEnumerable<object[]> ArrayData => new[] { new object[] { Consts.Ints3 }, new object[] { Consts.Ints30 } };

        [TestCaseSource(nameof(ArrayData))]
        public void Arrays(int[] value) { _ = value; }

        [TestCase(new[] { 1, 2, 3 })]
        public void ArraysInline(int[] value) { _ = value; }

        public static IEnumerable<object[]> DateData => new[] { new object[] { Consts.Date } };

        [TestCaseSource(nameof(DateData))]
        public void Dates(DateTime value) { _ = value; }

        [TestCase("2024-01-15T10:30:00")]
        public void DatesFromString(DateTime value) { _ = value; }

        public static IEnumerable<object[]> GuidData => new[] { new object[] { Consts.Id } };

        [TestCaseSource(nameof(GuidData))]
        public void Guids(Guid value) { _ = value; }

        public static IEnumerable<object[]> CustomerData => new[]
        {
            new object[] { new Customer() },
            new object[] { new CustomerWithToString() },
        };

        [TestCaseSource(nameof(CustomerData))]
        public void Customers(object value) { _ = value; }

        [TestCase(1, "two", 3.5)]
        public void Multi(int a, string b, double c) { _ = a; _ = b; _ = c; }

        [TestCase(1)]
        [TestCase("s")]
        [TestCase(1.5)]
        public void GenericMethod<T>(T value) { _ = value; }
    }
}
