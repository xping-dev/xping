// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rerun;

namespace Xping.Core.Tests.Rerun;

public sealed class DotnetTestModesTests
{
    [Theory]
    [InlineData("""{ "test": { "runner": "Microsoft.Testing.Platform" } }""")]
    [InlineData("""{ "test": { "runner": "microsoft.testing.platform" } }""")]
    [InlineData("\uFEFF{ \"test\": { \"runner\": \"Microsoft.Testing.Platform\" } }")]
    public void GlobalJsonSelectsMtp(string text) =>
        Assert.Equal(DotnetTestMode.Mtp, DotnetTestModes.FromGlobalJson(text));

    [Fact]
    public void GlobalJsonCommentsAndTrailingCommasAreRead() =>
        Assert.Equal(DotnetTestMode.Mtp, DotnetTestModes.FromGlobalJson(
            "{ // sdk\n \"sdk\": {}, /* x */ \"test\": { \"runner\": \"Microsoft.Testing.Platform\", }, }"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{ "test": "Microsoft.Testing.Platform" }""")]
    [InlineData("""{ "test": { "runner": 1 } }""")]
    [InlineData("""{ "test": { "runner": "\ud800" } }""")]
    public void AnUnreadableGlobalJsonIsVSTest(string? text) =>
        Assert.Equal(DotnetTestMode.VSTest, DotnetTestModes.FromGlobalJson(text));

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "test": { "runner": "VSTest" } }""")]
    [InlineData("""{ "Test": { "runner": "Microsoft.Testing.Platform" } }""")]
    [InlineData("""{ "test": { "RUNNER": "Microsoft.Testing.Platform" } }""")]
    [InlineData("""{ "runner": "Microsoft.Testing.Platform" }""")]
    public void AnyOtherGlobalJsonIsVSTest(string text) =>
        Assert.Equal(DotnetTestMode.VSTest, DotnetTestModes.FromGlobalJson(text));
}
