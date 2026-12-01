// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Diagnostics;

namespace Xping.Core.Tests.Config;

public sealed class ConfigLocationTests
{
    [Fact]
    public void TheDefaultFileIsAtTheRepoRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "repo");
        string current = Path.Combine(root, "src", "App");

        Assert.Equal(Path.Combine(root, ".xping.yml"), ConfigLocation.Resolve(root, current));
    }

    [Fact]
    public void OutsideARepoTheCurrentDirectoryIsUsed()
    {
        string current = Path.Combine(Path.GetTempPath(), "work");

        Assert.Equal(Path.Combine(current, ".xping.yml"), ConfigLocation.Resolve(null, current));
    }

    [Fact]
    public void NestedAndMisnamedFilesAreReported()
    {
        string[] tracked =
        [
            ".xping.yml",
            "src/.xping.yml",
            ".xping.yaml",
            "tests/unit/.xping.yaml",
            "samples/config/full.xping.yml",
            "docs/xping.yml",
            "a/.xping.yml.bak",
        ];

        IReadOnlyList<Diagnostic> ignored = ConfigLocation.IgnoredFiles(tracked);

        Assert.Equal([".xping.yaml", "src/.xping.yml", "tests/unit/.xping.yaml"], ignored.Select(d => d.File));
        Assert.All(ignored, d =>
        {
            Assert.Equal(DiagnosticCodes.ConfigFileIgnored, d.Code);
            Assert.Equal(DiagnosticSeverity.Warning, d.Severity);
            Assert.Equal(
                "ignored: Xping reads only the root `.xping.yml`; move per-folder policy into `overrides`", d.Message);
        });
    }

    [Fact]
    public void OnlyTheRootFileIsNotReported() =>
        Assert.Empty(ConfigLocation.IgnoredFiles([".xping.yml", "src/a.cs"]));
}
