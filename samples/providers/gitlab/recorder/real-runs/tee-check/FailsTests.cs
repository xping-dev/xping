// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Fails.Tests;

/// <summary>Fails on purpose: Spec 049 §10 check 7 pipes this run into tee.</summary>
public sealed class FailsTests
{
    [Xunit.Fact]
    public void Fails() => Xunit.Assert.Equal(2, 1 + 2);
}
