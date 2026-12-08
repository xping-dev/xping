// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using NUnit.Framework;

namespace Shop.Tests;

// parameterized: NUnit shortens a long string argument in the test's name, so the display name
// parses to another case than the arguments give.
public class PriceTests
{
    [TestCase(1.5, "EUR")]
    [TestCase(2.5, "a currency code far longer than NUnit prints in a name")]
    public void Prices(double amount, string currency) => Assert.That(amount, Is.GreaterThan(0));
}
