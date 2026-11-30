// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Acme.Shop.Tests
{
    [TestClass]
    public class ParamTests
    {
        [TestMethod]
        [DataRow(1)]
        [DataRow(-3)]
        public void Ints(int value) { _ = value; }

        [TestMethod]
        [DataRow(10.5)]
        [DataRow(0.1)]
        [DataRow(1e20)]
        [DataRow(-0.0)]
        [DataRow(double.NaN)]
        public void Doubles(double value) { _ = value; }

        public static IEnumerable<object[]> DecimalData => new[] { new object[] { 10.5m } };

        [TestMethod]
        [DynamicData(nameof(DecimalData))]
        public void Decimals(decimal value) { _ = value; }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void Bools(bool value) { _ = value; }

        [TestMethod]
        [DataRow(null)]
        public void Nulls(string? value) { _ = value; }

        [TestMethod]
        [DataRow('a')]
        public void Chars(char value) { _ = value; }

        [TestMethod]
        [DataRow("hello world")]
        [DataRow("say \"hi\"")]
        [DataRow("a,b")]
        [DataRow("x)y")]
        [DataRow("")]
        [DataRow(Consts.Long300)]
        [DataRow("line1\nline2")]
        public void Strings(string value) { _ = value; }

        [TestMethod]
        [DataRow(Consts.LongTailX)]
        [DataRow(Consts.LongTailY)]
        public void LongTails(string value) { _ = value; }

        [TestMethod]
        [DataRow(Color.Red)]
        public void Enums(Color value) { _ = value; }

        public static IEnumerable<object[]> ArrayData => new[] { new object[] { Consts.Ints3 }, new object[] { Consts.Ints30 } };

        [TestMethod]
        [DynamicData(nameof(ArrayData))]
        public void Arrays(int[] value) { _ = value; }

        [TestMethod]
        [DataRow(new[] { 1, 2, 3 })]
        public void ArraysInline(int[] value) { _ = value; }

        public static IEnumerable<object[]> DateData => new[] { new object[] { Consts.Date } };

        [TestMethod]
        [DynamicData(nameof(DateData))]
        public void Dates(DateTime value) { _ = value; }

        public static IEnumerable<object[]> GuidData => new[] { new object[] { Consts.Id } };

        [TestMethod]
        [DynamicData(nameof(GuidData))]
        public void Guids(Guid value) { _ = value; }

        public static IEnumerable<object[]> CustomerData => new[]
        {
            new object[] { new Customer() },
            new object[] { new CustomerWithToString() },
        };

        [TestMethod]
        [DynamicData(nameof(CustomerData))]
        public void Customers(object value) { _ = value; }

        [TestMethod]
        [DataRow(1, "two", 3.5)]
        public void Multi(int a, string b, double c) { _ = a; _ = b; _ = c; }

        [TestMethod]
        [DataRow(1)]
        [DataRow("s")]
        [DataRow(1.5)]
        public void GenericMethod<T>(T value) { _ = value; }
    }
}
