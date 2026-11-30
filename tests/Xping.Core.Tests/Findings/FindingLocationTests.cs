// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Session.Models.Executions;
using static Xping.Core.Tests.Findings.FindingSamples;

namespace Xping.Core.Tests.Findings;

public sealed class FindingLocationTests
{
    [Fact]
    public void ASessionLineBecomesAWholeLineSpanOnHead()
    {
        FindingLocation? location = FindingLocation.FromSession(new SourceLocation { File = "tests/CartTests.cs", Line = 42 });

        Assert.NotNull(location);
        Assert.Equal("tests/CartTests.cs", location.Path);
        Assert.Equal(LocationSide.Head, location.Side);
        Assert.Equal(new Span { Line = 42, Column = 1, EndLine = 43, EndColumn = 1 }, location.Span);
        Assert.Null(location.HeadPath);
    }

    [Fact]
    public void ASessionWithoutALineGivesNoSpan()
    {
        FindingLocation? location = FindingLocation.FromSession(new SourceLocation { File = "tests/CartTests.cs" });

        Assert.NotNull(location);
        Assert.Null(location.Span);
        Assert.Null(FindingLocation.FromSession(new SourceLocation { File = "tests/CartTests.cs", Line = 0 })!.Span);
    }

    [Theory]
    [InlineData("/home/runner/work/shop/tests/CartTests.cs")]
    [InlineData("C:/src/shop/tests/CartTests.cs")]
    [InlineData("C:\\src\\shop\\tests\\CartTests.cs")]
    [InlineData("")]
    public void AnAbsoluteSessionPathGivesNoLocation(string file) =>
        Assert.Null(FindingLocation.FromSession(new SourceLocation { File = file, Line = 3 }));

    [Fact]
    public void NoSessionSourceGivesNoLocation() => Assert.Null(FindingLocation.FromSession(null));

    [Fact]
    public void ABaseLocationInARenamedFileHasItsHeadPath()
    {
        FindingLocation location = new("tests/Legacy/A.cs", LocationSide.Base, Line(7), headPath: "tests/Core/A.cs");

        Assert.Equal("tests/Legacy/A.cs", location.Path);
        Assert.Equal("tests/Core/A.cs", location.PolicyPath);
        Assert.Equal("tests/Legacy/A.cs", new FindingLocation("tests/Legacy/A.cs", LocationSide.Base).PolicyPath);
    }

    [Fact]
    public void OnlyABaseLocationInARenamedFileHasAHeadPath()
    {
        Assert.Throws<ArgumentException>(() => new FindingLocation("a/B.cs", LocationSide.Head, headPath: "c/B.cs"));
        Assert.Throws<ArgumentException>(() => new FindingLocation("a/B.cs", LocationSide.Base, headPath: "a/B.cs"));
        Assert.Throws<ArgumentException>(() => new FindingLocation("a/B.cs", LocationSide.Base, headPath: "/c/B.cs"));
    }

    [Theory]
    [InlineData("/a")]
    [InlineData("a\\b")]
    [InlineData("./a")]
    [InlineData("a/../b")]
    [InlineData("a/./b")]
    [InlineData("a//b")]
    [InlineData("a/")]
    [InlineData("..")]
    [InlineData("")]
    public void ALocationPathMustBeRepoRelative(string path)
    {
        Assert.Throws<ArgumentException>(() => new FindingLocation(path, LocationSide.Head));
        Assert.Throws<ArgumentException>(() => new FileSubject(path));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("tests/Shop.Tests/CartTests.cs")]
    [InlineData(".github/workflows/ci.yml")]
    [InlineData("a/..b/c.")]
    public void ARepoRelativePathIsAccepted(string path) =>
        Assert.Equal(path, new FindingLocation(path, LocationSide.Base).Path);

    [Fact]
    public void ASpanMustBeOneBasedAndInOrder()
    {
        Assert.Throws<ArgumentException>(() =>
            new FindingLocation("a.cs", LocationSide.Head, new Span { Line = 0, Column = 1, EndLine = 1, EndColumn = 1 }));
        Assert.Throws<ArgumentException>(() =>
            new FindingLocation("a.cs", LocationSide.Head, new Span { Line = 3, Column = 5, EndLine = 3, EndColumn = 4 }));
    }
}
