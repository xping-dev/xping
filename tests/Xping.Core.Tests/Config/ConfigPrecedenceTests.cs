// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Diagnostics;
using static Xping.Core.Tests.Config.ConfigTestHelpers;

namespace Xping.Core.Tests.Config;

public sealed class ConfigPrecedenceTests
{
    private static readonly string RepoRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "repo");
    private static readonly string SubDirectory = System.IO.Path.Combine(RepoRoot, "src", "App");

    private static readonly XpingConfig File = Valid(
        "schemaVersion: \"1.0\"\nresults: [\"**/*.trx\"]\nhistory:\n  ref: team-history\n  retainDays: 30\n");

    [Fact]
    public void TheCommandLineWinsOverTheFile()
    {
        Assert.Equal("cli-history", ConfigPrecedence.HistoryRef("cli-history", File.History));
        Assert.Equal(7, ConfigPrecedence.RetainDays(7, File.History));

        ResultPatterns results = ConfigPrecedence.Results(["out/*.xml"], File.Results, RepoRoot, SubDirectory);
        Assert.Equal(["out/*.xml"], results.Patterns);
        Assert.True(results.FromCommandLine);
    }

    [Fact]
    public void TheFileWinsOverTheDefault()
    {
        Assert.Equal("team-history", ConfigPrecedence.HistoryRef(null, File.History));
        Assert.Equal(30, ConfigPrecedence.RetainDays(null, File.History));
        Assert.Equal(["**/*.trx"], ConfigPrecedence.Results(null, File.Results, RepoRoot, SubDirectory).Patterns);

        Assert.Equal("xping-history", ConfigPrecedence.HistoryRef(null, XpingConfig.Default.History));
        Assert.Equal(90, ConfigPrecedence.RetainDays(null, XpingConfig.Default.History));
        Assert.Empty(ConfigPrecedence.Results([], XpingConfig.Default.Results, RepoRoot, SubDirectory).Patterns);
    }

    [Fact]
    public void CommandLineValuesAreCheckedLikeFileValues()
    {
        Diagnostic? badRef = ConfigPrecedence.ValidateHistoryRef("HEAD");
        Diagnostic? badDays = ConfigPrecedence.ValidateRetainDays(0);

        Assert.NotNull(badRef);
        Assert.NotNull(badDays);
        Assert.Equal(DiagnosticSeverity.Error, badRef.Severity);
        Assert.Equal(SingleError("schemaVersion: \"1.0\"\nhistory:\n  ref: HEAD\n").Message, badRef.Message);
        Assert.Equal(SingleError("schemaVersion: \"1.0\"\nhistory:\n  retainDays: 0\n").Message, badDays.Message);
        Assert.NotNull(ConfigPrecedence.ValidateRetainDays(3651));
        Assert.Null(ConfigPrecedence.ValidateHistoryRef("xping-history"));
        Assert.Null(ConfigPrecedence.ValidateRetainDays(1));
        Assert.Null(ConfigPrecedence.ValidateRetainDays(3650));
    }

    [Fact]
    public void ConfigResultsAreAnchoredAtTheRepoRoot()
    {
        ResultPatterns fromFile = ConfigPrecedence.Results(null, File.Results, RepoRoot, SubDirectory);
        ResultPatterns fromOption = ConfigPrecedence.Results(["*.trx"], File.Results, RepoRoot, SubDirectory);

        Assert.Equal(RepoRoot, fromFile.BaseDirectory);
        Assert.False(fromFile.FromCommandLine);
        Assert.Equal(SubDirectory, fromOption.BaseDirectory);
    }
}
