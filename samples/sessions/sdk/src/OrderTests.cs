// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using NUnit.Framework;

namespace Shop.Tests;

// retry: fails on its first attempt and passes on the second. Fingerprinted, as every test of this
// file is, so its import has nothing to say about fingerprints.
public class OrderTests
{
    private static int _attempts;

    [Test]
    [Retry(2)]
    [TestFingerprint("orders-ship")]
    public void Ships() => Assert.That(++_attempts, Is.EqualTo(2), "the warehouse answered late");
}
