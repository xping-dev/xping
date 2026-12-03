// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Identity;

namespace Xping.Session.Tests.Identity;

/// <summary>Repository-relative source paths (Spec 020 §5.4, Spec 061 §3).</summary>
public sealed class SourcePathsTests
{
    [Theory]
    [InlineData("/home/runner/work/acme/acme/api/orders_test.go", "/home/runner/work/acme/acme", "api/orders_test.go")]
    [InlineData("/home/runner/work/acme/acme/api/orders_test.go", "/home/runner/work/acme/acme/", "api/orders_test.go")]
    [InlineData(@"D:\a\acme\acme\tests\CartTests.cs", @"D:\a\acme\acme", "tests/CartTests.cs")]
    [InlineData(@"d:\A\Acme\acme\tests\CartTests.cs", "D:/a/acme/acme", "tests/CartTests.cs")]
    [InlineData("./home/runner/work/acme/acme/x.js", "/home/runner/work/acme/acme", null)]
    [InlineData(@"\\server\share\acme\x.cs", @"\\server\share\acme", "x.cs")]
    public void AFileAttributeBecomesARepoRelativeSource(string file, string root, string? expected) =>
        Assert.Equal(expected, SourcePaths.RepoRelative(file, root));

    [Theory]
    [InlineData("/home/runner/work/acme/acme-other/x.js")]
    [InlineData("/home/runner/work/other/x.js")]
    [InlineData("/home/runner/work/acme/acme/../secrets/x.js")]
    [InlineData("/home/runner/work/acme/acme")]
    [InlineData("/home/runner/work/acme/acme/")]
    [InlineData("/Home/Runner/Work/acme/acme/x.js")]
    public void AFileOutsideTheRepositoryIsDropped(string file) =>
        Assert.Null(SourcePaths.RepoRelative(file, "/home/runner/work/acme/acme"));

    [Theory]
    [InlineData("tests/test_orders.py")]
    [InlineData("./tests/test_orders.py")]
    [InlineData("../tests/test_orders.py")]
    [InlineData("C:tests/x.cs")]
    public void ARelativeFileIsDropped(string file) =>
        Assert.Null(SourcePaths.RepoRelative(file, "/home/runner/work/acme/acme"));

    [Theory]
    [InlineData(null, "/r")]
    [InlineData("/r/x.cs", null)]
    [InlineData("/r/x.cs", " ")]
    [InlineData("/r/x.cs", "relative/root")]
    public void NoFileOrNoRootedRootGivesNoSource(string? file, string? root) =>
        Assert.Null(SourcePaths.RepoRelative(file, root));

    [Theory]
    [InlineData("/x", true)]
    [InlineData(@"\\server\share", true)]
    [InlineData(@"C:\x", true)]
    [InlineData("c:/x", true)]
    [InlineData("C:x", false)]
    [InlineData("x/y", false)]
    [InlineData("", false)]
    public void RootedIsTheSameOnEveryHost(string path, bool rooted) =>
        Assert.Equal(rooted, SourcePaths.IsRooted(path));
}
