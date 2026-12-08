// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System;
using NUnit.Framework;

namespace Shop.Tests;

// keys, ci, local: a fingerprinted test, an inherited fingerprinted one and an FQN-keyed one.
public class CartTests
{
    [Test]
    [TestFingerprint("cart-adds-item")]
    public void AddsItem() => Assert.That(1 + 1, Is.EqualTo(2));

    [Test]
    public void Empties() => Assert.That(new int[0], Is.Empty);
}

public abstract class CartTestsBase
{
    [Test]
    [TestFingerprint("cart-removes")]
    public void Removes() => Assert.Pass();
}

public class SqlCartTests : CartTestsBase
{
}

// The project's own fingerprint attribute: the SDK matches it by name, as the CLI does.
[AttributeUsage(AttributeTargets.Method)]
public sealed class TestFingerprintAttribute(string value) : Attribute
{
    public string Value { get; } = value;
}
