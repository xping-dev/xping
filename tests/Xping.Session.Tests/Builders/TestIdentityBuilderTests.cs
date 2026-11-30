// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Session.Tests.Builders;

public sealed class TestIdentityBuilderTests
{
    [Fact]
    public void AnIdentityWithoutANameCannotBeBuilt() =>
        Assert.Throws<InvalidOperationException>(() => new TestIdentityBuilder().WithFingerprint("pin").Build());

    [Fact]
    public void BlankOptionalValuesAreAbsent()
    {
        TestIdentity identity = new TestIdentityBuilder()
            .WithFullyQualifiedName("A.B")
            .WithFingerprint(" ")
            .WithConcreteClass("")
            .WithCaseId("", CaseIdSource.Producer)
            .WithDisplayName(" ")
            .WithAssembly(null)
            .WithSource(" ", 3)
            .Build();

        Assert.Equal(
            new TestIdentity { Key = "fqn:A.B", KeyKind = IdentityKeyKind.Fqn, FullyQualifiedName = "A.B" },
            identity);
    }

    [Fact]
    public void TheDeclaringClassIsNotRecordedAsTheConcreteClass()
    {
        TestIdentity identity = new TestIdentityBuilder()
            .WithFullyQualifiedName("Shop.Tests.CartTests.AddsItem")
            .WithConcreteClass("Shop.Tests.CartTests")
            .WithFingerprint("pin")
            .Build();

        Assert.Null(identity.ConcreteClass);
        Assert.Equal("fp:pin", identity.Key);
    }

    [Fact]
    public void ANonPositiveLineIsAbsent() =>
        Assert.Null(new TestIdentityBuilder().WithFullyQualifiedName("A.B").WithSource("a.cs", 0).Build().Source!.Line);

    [Fact]
    public void TheSourceFileUsesForwardSlashes() =>
        Assert.Equal(
            new SourceLocation { File = "tests/Shop.Tests/CartTests.cs", Line = 12 },
            new TestIdentityBuilder().WithFullyQualifiedName("A.B").WithSource(@"tests\Shop.Tests\CartTests.cs", 12).Build().Source);
}
