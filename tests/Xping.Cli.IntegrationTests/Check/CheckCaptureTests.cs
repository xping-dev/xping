// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.IO.Compression;
using System.Text.Json.Nodes;
using Xping.Cli.IntegrationTests.Check.Local;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests.Check;

/// <summary><c>check</c> over capture groups (Spec 080 §6.3), on the hand-built sample group.</summary>
public sealed class CheckCaptureTests : IDisposable
{
    private static readonly string Sample = RepositoryPaths.Combine("samples", "capture", "groups", "complete");

    private readonly List<IDisposable> _cleanup = [];

    public void Dispose()
    {
        foreach (IDisposable item in _cleanup)
            item.Dispose();
    }

    private T Own<T>(T item)
        where T : IDisposable
    {
        _cleanup.Add(item);
        return item;
    }

    private static void PlaceGroup(string root, string head, string runId)
    {
        string group = Path.Combine(root, ".xping", "capture", "20261202T101500Z-3f2b9c1e");
        Directory.CreateDirectory(group);
        JsonNode summary = JsonNode.Parse(File.ReadAllText(Path.Combine(Sample, "summary.json")))!;
        summary["headCommit"] = head;
        summary["run"]!["runId"] = runId;
        File.WriteAllText(Path.Combine(group, "summary.json"), summary.ToJsonString());
        foreach (string session in Directory.EnumerateFiles(Sample, "session-*.json"))
        {
            using FileStream file = File.Create(Path.Combine(group, Path.GetFileName(session) + ".gz"));
            using GZipStream gzip = new(file, CompressionLevel.Optimal);
            gzip.Write(File.ReadAllBytes(session));
        }
    }

    [Fact]
    public void LocalCheckReadsTheCaptureGroup()
    {
        LocalRepo repo = Own(LocalRepo.WithMain(("README.md", "# Acme\n")));
        PlaceGroup(repo.Root, repo.Clone.Run("rev-parse", "HEAD"), "12345");

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(3, run.Result.Inputs.Results.Count);
        Assert.Equal(
            ["fqn:Shop.Tests.CartTests.Empties", "fqn:Shop.Tests.CartTests.Total"],
            run.Result.Findings.Where(f => f.RuleId == "XP005").Select(f => Assert.IsType<ReportedTestSubject>(f.Subject).Key).Order(StringComparer.Ordinal));
        Assert.False(repo.Fetched);
    }

    [Fact]
    public void CiReadsThisRunsCaptureGroupInsteadOfConfigResults()
    {
        TempGitRepo repo = Own(TempGitRepo.Init());
        string baseSha = repo.Commit("base", (".xping.yml", "schemaVersion: \"1.0\"\nresults:\n  - \"out/*.xml\"\n"));
        repo.Run("checkout", "-q", "-b", "feature");
        string head = repo.Commit("docs", ("README.md", "# Acme\n"));
        PlaceGroup(repo.Root, head, "4242");
        HistoryBranch history = Own(HistoryBranch.Create());

        CheckRun run = CheckHarness.Run(
            repo.Root,
            ["--format", "json", "--no-comment"],
            [CheckHarness.Adapter(CheckHarness.PullRequest(baseSha, head))],
            new TestHistoryFactory(() => history.Store()));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.All(run.Result.Inputs.Results, r => Assert.StartsWith(".xping/capture/", r.Path, StringComparison.Ordinal));
        Assert.Equal(2, run.Result.Findings.Count(f => f.RuleId == "XP005"));
        Assert.Contains(DiagnosticCodes.ResultsFromCaptureOnly, CheckHarness.Codes(run.Result));
        Assert.DoesNotContain(DiagnosticCodes.ResultPatternMatchedNothing, CheckHarness.Codes(run.Result));
    }
}
