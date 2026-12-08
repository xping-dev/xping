// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using NUnit.Framework;

namespace Shop.Tests;

// indistinct: one generic test run once per type argument. The type arguments are not arguments, so
// both executions have the same key and no case.
public class RegionTests
{
    [TestCase(TypeArgs = new[] { typeof(int) })]
    [TestCase(TypeArgs = new[] { typeof(string) })]
    public void Ships<T>() => Assert.That(typeof(T), Is.EqualTo(typeof(int)));
}
