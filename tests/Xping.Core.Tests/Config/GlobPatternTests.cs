// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Diagnostics;
using static Xping.Core.Tests.Config.ConfigTestHelpers;

namespace Xping.Core.Tests.Config;

public sealed class GlobPatternTests
{
    [Theory]
    [InlineData("/abs", "starts with '/'")]
    [InlineData("C:/x", "names a drive")]
    [InlineData("a\\b", "contains '\\'")]
    [InlineData("../x", "contains a '..' segment")]
    [InlineData("./x", "contains a '.' segment")]
    [InlineData("a/./b", "contains a '.' segment")]
    [InlineData("dir/", "ends with '/'; write 'dir/**'")]
    [InlineData("a?", "contains '?'")]
    [InlineData("{a,b}", "contains '{'")]
    [InlineData("a}", "contains '}'")]
    [InlineData("!x", "contains '!'")]
    public void UnsupportedGlobSyntaxIsAnError(string pattern, string message)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        Assert.Null(GlobPattern.TryParse(pattern, out string? error));
        Assert.Contains(message, error, StringComparison.Ordinal);

        string quoted = "'" + pattern.Replace("'", "''", StringComparison.Ordinal) + "'";
        Diagnostic diagnostic = SingleError($"schemaVersion: \"1.0\"\nresults: [{quoted}]\n");
        Assert.Equal(error, diagnostic.Message);
        Assert.Equal((2, 11), (diagnostic.Line, diagnostic.Column));
    }

    [Fact]
    public void GlobsAreAnchoredAtTheRoot()
    {
        GlobPattern root = Parse("*.yml");

        Assert.True(root.IsMatch("a.yml"));
        Assert.False(root.IsMatch("dir/a.yml"));
        Assert.True(Parse("src/*.cs").IsMatch("src/a.cs"));
        Assert.False(Parse("src/*.cs").IsMatch("lib/src/a.cs"));
    }

    [Fact]
    public void DoubleStarMatchesAnyDepthIncludingNone()
    {
        GlobPattern any = Parse("**/*.yml");

        Assert.True(any.IsMatch("a.yml"));
        Assert.True(any.IsMatch("x/a.yml"));
        Assert.True(any.IsMatch("x/y/z/a.yml"));
        Assert.True(Parse("src/**/a.cs").IsMatch("src/a.cs"));
        Assert.True(Parse("src/**/a.cs").IsMatch("src/x/y/a.cs"));
    }

    [Fact]
    public void ATrailingDoubleStarMatchesEveryFileBelow()
    {
        GlobPattern legacy = Parse("legacy/**");

        Assert.True(legacy.IsMatch("legacy/a.cs"));
        Assert.True(legacy.IsMatch("legacy/x/a.cs"));
        Assert.False(legacy.IsMatch("legacy"));
        Assert.False(legacy.IsMatch("legacyx/a.cs"));
    }

    [Fact]
    public void StarsMatchDotNames()
    {
        Assert.True(Parse("*/workflows/*.yml").IsMatch(".github/workflows/ci.yml"));
        Assert.True(Parse("**/*.yml").IsMatch(".github/workflows/ci.yml"));
        Assert.True(Parse("*").IsMatch(".hidden"));
    }

    [Fact]
    public void BracketsAreLiteral()
    {
        GlobPattern route = Parse("app/[id]/page.test.tsx");

        Assert.True(route.IsMatch("app/[id]/page.test.tsx"));
        Assert.False(route.IsMatch("app/i/page.test.tsx"));
    }

    [Fact]
    public void GlobsAreCaseSensitive()
    {
        Assert.False(Parse("src/**").IsMatch("SRC/a.cs"));
        Assert.False(Parse("*.CS").IsMatch("a.cs"));
        Assert.True(Parse("*.CS").IsMatch("a.CS"));
    }

    [Fact]
    public void ThePatternIsKeptAsWritten() =>
        Assert.Equal("legacy/**", Parse("legacy/**").Pattern);

    private static GlobPattern Parse(string pattern)
    {
        GlobPattern? glob = GlobPattern.TryParse(pattern, out string? error);
        Assert.True(glob is not null, error);
        return glob!;
    }
}
