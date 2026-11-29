// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Session.Tests.Builders;

public sealed class TestIdentityBuilderTests
{
    [Fact]
    public void TheInterimKeyIsTheFingerprintOrTheNamePlusTheCase()
    {
        Assert.Equal("A.B", new TestIdentityBuilder().WithFullyQualifiedName("A.B").Build().Key);
        Assert.Equal("pin", new TestIdentityBuilder().WithFullyQualifiedName("A.B").WithFingerprint("pin").Build().Key);
        Assert.Equal(
            "A.B#case:x",
            new TestIdentityBuilder().WithFullyQualifiedName("A.B").WithCaseId("x", CaseIdSource.DisplayName).Build().Key);
    }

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
            new TestIdentity { Key = "A.B", KeyKind = IdentityKeyKind.Fqn, FullyQualifiedName = "A.B" },
            identity);
    }

    [Fact]
    public void ANonPositiveLineIsAbsent() =>
        Assert.Null(new TestIdentityBuilder().WithFullyQualifiedName("A.B").WithSource("a.cs", 0).Build().Source!.Line);
}
