// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Testing;
using Xping.Testing.Providers;

namespace Xping.Cli.IntegrationTests.Analyze;

/// <summary><c>xping analyze</c>'s single form over a real git repository (Spec 027 §5, §6.1, §8).</summary>
public sealed class AnalyzeSingleFormTests : IDisposable
{
    private const string Production = """
        namespace Acme;

        public sealed class Cart
        {
            public int Count { get; private set; }

            public void Add() => Count++;
        }
        """;

    private const string Tests = """
        using Xunit;

        namespace Acme.Tests;

        public class CartTests
        {
            [Fact]
            public void AddCounts()
            {
                var cart = new Cart();
                cart.Add();
                Assert.Equal(1, cart.Count);
            }
        }
        """;

    private const string ChangedTests = """
        using Xunit;

        namespace Acme.Tests;

        public class CartTests
        {
            [Fact]
            public void AddCountsOne()
            {
                var cart = new Cart();
                cart.Add();
                Assert.Equal(1, cart.Count);
                Assert.True(cart.Count > 0);
            }
        }
        """;

    private const string AgentPolicy = """
        schemaVersion: "1.0"
        policy:
          agents:
            categories:
              weakening: block
        """;

    private static readonly string InvalidConfig =
        File.ReadAllText(RepositoryPaths.Combine("samples", "config", "invalid", "unknown-key.xping.yml"));

    private readonly List<IDisposable> _cleanup = [];

    public void Dispose()
    {
        foreach (IDisposable item in _cleanup)
            item.Dispose();
    }

    /// <summary>main: the production file and a test; feature: the test changed.</summary>
    private (TempGitRepo Repo, string Base, string Head) Branched(params (string Path, string Text)[] headFiles)
    {
        TempGitRepo repo = TempGitRepo.Init();
        _cleanup.Add(repo);
        string baseSha = repo.Commit("base", ("src/Cart.cs", Production), ("tests/CartTests.cs", Tests));
        repo.Run("checkout", "-q", "-b", "feature");
        string head = repo.Commit("change", [("tests/CartTests.cs", ChangedTests), .. headFiles]);
        return (repo, baseSha, head);
    }

    private static string[] Args(string repo, params string[] more) =>
        ["--repo", repo, "--base", "main", "--head", "feature", "--format", "json", .. more];

    private static string[] Codes(CheckResult result) => [.. result.Diagnostics.Select(d => d.Code)];

    [Fact]
    public void TheSingleFormPrintsACheckResult()
    {
        (TempGitRepo repo, string baseSha, string head) = Branched();

        var (exitCode, output, _) = Analyzer.Run(Args(repo.Root));

        Assert.Equal(ExitCodes.Success, exitCode);
        CheckResult result = Analyzer.Read(output);
        Assert.Equal(CheckMode.Batch, result.Mode);
        Assert.Equal(CheckOutcome.Pass, result.Outcome);
        Assert.Equal(new BaseInput(baseSha, "main"), result.Inputs.Base);
        Assert.Equal(new HeadInput(head, "feature"), result.Inputs.Head);
        Assert.Equal(new ChangeCounts(1, 1), result.Inputs.Changes);
        Assert.Empty(result.Inputs.Results);
        Assert.Null(result.Inputs.History);
        Assert.Null(result.Inputs.Provider);
        Assert.Equal(Authorship.Unknown, result.Policy!.Authorship);
        Assert.Equal(AppliedPolicy.Base, result.Policy.Applied);

        using JsonDocument document = JsonDocument.Parse(output);
        string[] stages = [.. document.RootElement.GetProperty("timing").GetProperty("stages").EnumerateArray().Select(s => s.GetProperty("name").GetString()!)];
        Assert.Equal(["startup", "git", "analysis", "rules", "policy"], stages);
    }

    [Fact]
    public void TheSingleFormExitsAsCheckWould()
    {
        (TempGitRepo repo, _, _) = Branched();

        var (passExit, passOutput, _) = Analyzer.Run(Args(repo.Root));
        var (errorExit, errorOutput, _) = Analyzer.Run(
            ["--repo", repo.Root, "--base", "main", "--head", new string('0', 40), "--format", "json"]);

        Assert.Equal(passExit, Analyzer.Read(passOutput).ExitCode);
        Assert.Equal(ExitCodes.InputError, errorExit);
        Assert.Equal(errorExit, Analyzer.Read(errorOutput).ExitCode);
    }

    [Fact]
    public void TheDiffIsFromTheMergeBase()
    {
        (TempGitRepo repo, string baseSha, _) = Branched();
        repo.Run("checkout", "-q", "main");
        string advanced = repo.Commit("later on main", ("src/Other.cs", "namespace Acme;\n\npublic sealed class Other { }\n"));

        var (exitCode, output, _) = Analyzer.Run(Args(repo.Root));

        Assert.Equal(ExitCodes.Success, exitCode);
        CheckResult result = Analyzer.Read(output);
        Assert.Equal(new BaseInput(baseSha, "main"), result.Inputs.Base);
        Assert.NotEqual(advanced, baseSha);
        Assert.Equal(new ChangeCounts(1, 1), result.Inputs.Changes);
    }

    [Fact]
    public void ABareCloneGivesTheSameResult()
    {
        (TempGitRepo repo, _, _) = Branched();
        using TempDirectory bare = new();
        repo.Run("clone", "-q", "--bare", repo.Root, bare.Path);

        var (_, worktree, _) = Analyzer.Run(Args(repo.Root));
        var (exitCode, fromBare, _) = Analyzer.Run(Args(bare.Path));

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(Analyzer.Comparable(worktree), Analyzer.Comparable(fromBare));
    }

    [Fact]
    public void TheCheckoutDoesNotMatter()
    {
        (TempGitRepo repo, _, _) = Branched();
        var (_, before, _) = Analyzer.Run(Args(repo.Root));

        repo.Run("checkout", "-q", "main");
        repo.Write("tests/CartTests.cs", "// rewritten in the working tree\n");
        repo.Write("tests/UntrackedTests.cs", "public class UntrackedTests { }\n");
        var (_, after, _) = Analyzer.Run(Args(repo.Root));

        Assert.Equal(Analyzer.Comparable(before), Analyzer.Comparable(after));
    }

    [Fact]
    public void ConfigComesFromTheCommits()
    {
        (TempGitRepo repo, _, _) = Branched();

        // Read from the working tree, this file would be exit 2.
        repo.Write(".xping.yml", InvalidConfig);
        var (exitCode, output, _) = Analyzer.Run(Args(repo.Root));

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.DoesNotContain(DiagnosticCodes.ConfigInvalid, Codes(Analyzer.Read(output)));
    }

    [Fact]
    public void AnInvalidHeadConfigIsATupleError()
    {
        (TempGitRepo repo, _, _) = Branched((".xping.yml", InvalidConfig));

        var (exitCode, output, _) = Analyzer.Run(Args(repo.Root));

        Assert.Equal(ExitCodes.InputError, exitCode);
        CheckResult result = Analyzer.Read(output);
        Assert.Equal(CheckOutcome.Error, result.Outcome);
        Assert.Equal(CheckMode.Batch, result.Mode);
        Assert.Contains(DiagnosticCodes.ConfigInvalid, Codes(result));
    }

    [Fact]
    public void AnInvalidBaseConfigIsAWarningAndTheDefaults()
    {
        TempGitRepo repo = TempGitRepo.Init();
        _cleanup.Add(repo);
        repo.Commit("base", ("src/Cart.cs", Production), ("tests/CartTests.cs", Tests), (".xping.yml", InvalidConfig));
        repo.Run("checkout", "-q", "-b", "feature");
        repo.Run("rm", "-q", ".xping.yml");
        repo.Commit("change", ("tests/CartTests.cs", ChangedTests));

        var (exitCode, output, _) = Analyzer.Run(Args(repo.Root));

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Contains(DiagnosticCodes.BaseConfigUnusable, Codes(Analyzer.Read(output)));
    }

    [Fact]
    public void AMissingCommitIsATupleError()
    {
        (TempGitRepo repo, _, _) = Branched();

        var (exitCode, output, _) = Analyzer.Run(
            ["--repo", repo.Root, "--base", "no-such-branch", "--head", "feature", "--format", "json"]);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Equal([DiagnosticCodes.DiffBaseNotFound], Codes(Analyzer.Read(output)));
    }

    [Fact]
    public void UnrelatedHistoriesAreATupleError()
    {
        (TempGitRepo repo, _, _) = Branched();
        repo.Run("checkout", "-q", "--orphan", "other");
        repo.Commit("unrelated", ("README.md", "other\n"));

        var (exitCode, output, _) = Analyzer.Run(
            ["--repo", repo.Root, "--base", "other", "--head", "feature", "--format", "json"]);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Equal([DiagnosticCodes.DiffBaseNotFound], Codes(Analyzer.Read(output)));
    }

    [Fact]
    public void AMissingRepoIsATupleError()
    {
        using TempDirectory first = new();
        using TempDirectory second = new();
        string[] args = ["--repo", "clones/gone", "--base", "main", "--head", "feature", "--format", "json"];

        var (exitCode, output, _) = Analyzer.Run(args, first.Path);
        var (_, again, _) = Analyzer.Run(args, second.Path);

        Assert.Equal(ExitCodes.InputError, exitCode);
        CheckResult result = Analyzer.Read(output);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.WorkspaceUnavailable, diagnostic.Code);
        Assert.Contains("clones/gone", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(first.Path, output, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Analyzer.Comparable(output), Analyzer.Comparable(again));
    }

    [Fact]
    public void CiVariablesAreIgnored()
    {
        (TempGitRepo repo, _, _) = Branched();
        FakeEnvironment ci = new(
            ("GITHUB_ACTIONS", "true"),
            ("GITHUB_EVENT_NAME", "pull_request"),
            ("GITHUB_BASE_REF", "elsewhere"),
            ("GITHUB_SHA", new string('1', 40)),
            ("GITLAB_CI", "true"),
            ("CI_MERGE_REQUEST_IID", "7"),
            ("CI_MERGE_REQUEST_DIFF_BASE_SHA", new string('2', 40)));

        var (_, plain, _) = Analyzer.Run(Args(repo.Root));
        var (exitCode, inCi, _) = Analyzer.Run(Args(repo.Root), environment: ci);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Null(Analyzer.Read(inCi).Inputs.Provider);
        Assert.Equal(Analyzer.Comparable(plain), Analyzer.Comparable(inCi));
    }

    [Fact]
    public void TheClonePathIsNotInTheOutput()
    {
        (TempGitRepo repo, _, _) = Branched();
        using TempDirectory one = new();
        using TempDirectory two = new();
        string first = Path.Combine(one.Path, "clone");
        string second = Path.Combine(two.Path, "somewhere", "else");
        repo.Run("clone", "-q", "--no-checkout", repo.Root, first);
        repo.Run("clone", "-q", "--no-checkout", repo.Root, second);

        // A clone has only main locally; origin/feature names the head.
        static string[] ArgsFor(string clone) => ["--repo", clone, "--base", "origin/main", "--head", "origin/feature", "--format", "json"];
        var (_, fromFirst, _) = Analyzer.Run(ArgsFor(first));
        var (_, fromSecond, _) = Analyzer.Run(ArgsFor(second));

        Assert.Equal(CheckOutcome.Pass, Analyzer.Read(fromFirst).Outcome);
        Assert.Equal(Analyzer.Comparable(fromFirst), Analyzer.Comparable(fromSecond));
        Assert.DoesNotContain(one.Path, fromFirst, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(two.Path, fromSecond, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AgentAppliesTheAgentOverlay()
    {
        TempGitRepo repo = TempGitRepo.Init();
        _cleanup.Add(repo);
        repo.Commit("base", ("src/Cart.cs", Production), ("tests/CartTests.cs", Tests), (".xping.yml", AgentPolicy));
        repo.Run("checkout", "-q", "-b", "feature");
        repo.Commit("change", ("tests/CartTests.cs", ChangedTests));

        var (_, human, _) = Analyzer.Run(Args(repo.Root));
        var (exitCode, agent, _) = Analyzer.Run(Args(repo.Root, "--agent"));

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(new PolicySummary(Authorship.Unknown, AppliedPolicy.Base, []), Analyzer.Read(human).Policy);
        Assert.Equal(
            new PolicySummary(Authorship.Agent, AppliedPolicy.Agent, [new PolicySignal("agentFlag", "Marked as agent-authored by the caller.")]),
            Analyzer.Read(agent).Policy);
    }

    [Fact]
    public void AnUnwritableOutputIsAnInputError()
    {
        (TempGitRepo repo, _, _) = Branched();
        using TempDirectory directory = new();

        // A file where the output's directory should be (a missing directory is created).
        directory.Write("blocker", "a file");
        string path = Path.Combine(directory.Path, "blocker", "result.json");

        var (exitCode, output, error) = Analyzer.Run(Args(repo.Root, "--output", path));

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Empty(output);
        Assert.Contains("cannot write ", error, StringComparison.Ordinal);
        Assert.Contains("result.json", error, StringComparison.Ordinal);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData("text")]
    [InlineData("json")]
    public void TheDiagnosticsGoToStandardErrorOnce(string format)
    {
        (TempGitRepo repo, _, _) = Branched((".xping.yml", InvalidConfig));

        var (exitCode, output, error) = Analyzer.Run(["--repo", repo.Root, "--base", "main", "--head", "feature", "--format", format]);

        Assert.Equal(ExitCodes.InputError, exitCode);
        const string line = ".xping.yml:3:1: unknown key 'polcy'";
        Assert.Equal(error.IndexOf(line, StringComparison.Ordinal), error.LastIndexOf(line, StringComparison.Ordinal));
        Assert.Contains(line, error, StringComparison.Ordinal);
        if (format == "text")
            Assert.Contains("Check failed: invalid input. Exit 2.\nDiagnostics: 1 error (on stderr).\n", output, StringComparison.Ordinal);
        else
            Assert.Equal(DiagnosticCodes.ConfigInvalid, Assert.Single(Analyzer.Read(output).Diagnostics).Code);
    }

    [Fact]
    public void AnalyzeWritesTextAndJsonThroughTheReporters()
    {
        (TempGitRepo repo, string baseSha, _) = Branched();
        using TempDirectory directory = new();
        string json = Path.Combine(directory.Path, "out", "result.json");
        string text = Path.Combine(directory.Path, "out", "result.txt");

        var (jsonExit, jsonOutput, _) = Analyzer.Run(Args(repo.Root, "--output", json));
        var (textExit, textOutput, _) = Analyzer.Run(["--repo", repo.Root, "--base", "main", "--head", "feature", "--output", text]);
        var (_, stdout, _) = Analyzer.Run(["--repo", repo.Root, "--base", "main", "--head", "feature"]);

        Assert.Equal(ExitCodes.Success, jsonExit);
        Assert.Equal(ExitCodes.Success, textExit);
        Assert.Empty(jsonOutput);
        Assert.Empty(textOutput);
        Assert.Equal(CheckMode.Batch, Analyzer.Read(File.ReadAllText(json)).Mode);
        string report = File.ReadAllText(text);
        Assert.StartsWith("Batch analysis: base ", report, StringComparison.Ordinal);
        Assert.Contains(baseSha[..7], report.Split('\n')[0], StringComparison.Ordinal);
        Assert.Contains("\nPassed", report, StringComparison.Ordinal);

        // Without --output, the same report on stdout up to the diagnostics, which the file lists
        // and stdout only counts (Spec 034 §6.5).
        Assert.Contains("\nDiagnostics (", report, StringComparison.Ordinal);
        Assert.Contains("\nDiagnostics: ", stdout, StringComparison.Ordinal);
        string head = report[..report.IndexOf("\nDiagnostics (", StringComparison.Ordinal)];
        Assert.StartsWith(head, stdout, StringComparison.Ordinal);
    }
}
