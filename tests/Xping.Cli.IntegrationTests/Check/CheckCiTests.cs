// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xping.Cli.Analysis;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Reporters.Json;
using Xping.Testing;
using Xping.Testing.Cli;

namespace Xping.Cli.IntegrationTests.Check;

/// <summary>
/// <c>xping check</c> in CI mode without a provider and without results (Spec 038 phase 1): the
/// diff, the rules, the result, the exit codes and the stages, over a real git repository.
/// </summary>
public sealed class CheckCiTests : IDisposable
{
    internal const string Production = """
        namespace Acme;

        public sealed class Cart
        {
            public int Count { get; private set; }

            public void Add() => Count++;
        }
        """;

    internal const string Tests = """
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
                Assert.True(cart.Count > 0);
            }
        }
        """;

    // The same test with an assertion gone: XP001.
    internal const string WeakenedTests = """
        using Xunit;

        namespace Acme.Tests;

        public class CartTests
        {
            [Fact]
            public void AddCounts()
            {
                var cart = new Cart();
                cart.Add();
                Assert.True(cart.Count > 0);
            }
        }
        """;

    internal const string BlockPolicy = """
        schemaVersion: "1.0"
        policy:
          rules:
            XP001: block
        """;

    internal static readonly string InvalidConfig =
        File.ReadAllText(RepositoryPaths.Combine("samples", "config", "invalid", "unknown-key.xping.yml"));

    private readonly List<IDisposable> _cleanup = [];

    public void Dispose()
    {
        foreach (IDisposable item in _cleanup)
            item.Dispose();
    }

    private TempGitRepo NewRepo()
    {
        TempGitRepo repo = TempGitRepo.Init();
        _cleanup.Add(repo);
        return repo;
    }

    /// <summary>main: the production file, a test and the block policy; feature: an assertion removed.</summary>
    private (TempGitRepo Repo, string Base, string Head) Weakened()
    {
        TempGitRepo repo = NewRepo();
        string baseSha = repo.Commit("base", (".xping.yml", BlockPolicy), ("src/Cart.cs", Production), ("tests/CartTests.cs", Tests));
        repo.Run("checkout", "-q", "-b", "feature");
        string head = repo.Commit("weaken", ("tests/CartTests.cs", WeakenedTests));
        return (repo, baseSha, head);
    }

    private static (int ExitCode, string Output, string Error) Check(string currentDirectory, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = TestCli.Run(
            ["check", .. args], output, error, configureServices: services => services.AddSingleton<Hosting.IWorkspace>(new StubWorkspace(currentDirectory)));
        return (exitCode, output.ToString(), error.ToString());
    }

    private static CheckResult Read(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return CheckResultReader.Read(stream).Result ?? throw new InvalidOperationException("Not a check result: " + json);
    }

    private static string[] Codes(CheckResult result) => [.. result.Diagnostics.Select(d => d.Code)];

    private static string[] Stages(CheckResult result) => [.. result.Timing!.Stages.Select(stage => stage.Name)];

    [Fact]
    public void ARemovedAssertionBlocksWithInputsFromTheChangeSet()
    {
        (TempGitRepo repo, string baseSha, string head) = Weakened();

        var (exitCode, output, _) = Check(repo.Root, "--base", "main", "--format", "json");

        Assert.Equal(ExitCodes.Blocked, exitCode);
        CheckResult result = Read(output);
        Assert.Equal(CheckMode.Ci, result.Mode);
        Assert.Equal(CheckOutcome.Block, result.Outcome);
        Assert.Equal(["XP001", "XP008"], result.Findings.Select(finding => finding.RuleId).Order(StringComparer.Ordinal));
        Assert.Equal(PolicyLevel.Block, result.Findings.Single(finding => finding.RuleId == "XP001").Level);
        Assert.Equal(new BaseInput(baseSha, "main"), result.Inputs.Base);
        Assert.Equal(new HeadInput(head), result.Inputs.Head);
        Assert.Equal(new ChangeCounts(1, 1), result.Inputs.Changes);
        Assert.Null(result.Inputs.Provider);
        Assert.Null(result.Inputs.Run);
        Assert.Equal(Authorship.Unknown, result.Policy!.Authorship);

        // No results yet: XP005 skips (Spec 038 §5.1).
        Assert.Contains(DiagnosticCodes.RuleSkipped, Codes(result));
    }

    [Fact]
    public void StagesAreListedOnceInTheFixedOrder()
    {
        (TempGitRepo repo, _, _) = Weakened();

        var (_, output, _) = Check(repo.Root, "--base", "main", "--format", "json");

        CheckResult result = Read(output);
        Assert.Equal(["startup", "provider", "git", "analysis", "import", "history", "rules", "policy"], Stages(result));
        Assert.True(result.Timing!.DurationMs >= result.Timing.Stages.Sum(stage => stage.DurationMs) - result.Timing.Stages.Count);
    }

    [Fact]
    public void NoContextAndNoBaseExits2WithAHint()
    {
        TempGitRepo repo = NewRepo();
        repo.Commit("init", ("README.md", "# repo"));

        var (exitCode, output, error) = Check(repo.Root, "--format", "json");

        Assert.Equal(ExitCodes.InputError, exitCode);
        CheckResult result = Read(output);
        Assert.Equal(CheckOutcome.Error, result.Outcome);
        Assert.Equal([DiagnosticCodes.DiffBaseNotFound], Codes(result));
        Assert.Contains("Pass `--base <ref>`, or `--local` on a developer machine.", error, StringComparison.Ordinal);

        // An error result lists the stages that ran.
        Assert.Equal(["startup", "provider", "git"], Stages(result));
    }

    [Fact]
    public void ProviderNoneIsTheSameAsNoContext()
    {
        TempGitRepo repo = NewRepo();
        repo.Commit("init", ("README.md", "# repo"));

        var (exitCode, output, _) = Check(repo.Root, "--provider", "none", "--format", "json");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Equal([DiagnosticCodes.DiffBaseNotFound], Codes(Read(output)));
    }

    [Fact]
    public void NotAGitRepositoryExits2()
    {
        using var directory = new TempDirectory();

        var (exitCode, output, _) = Check(directory.Path, "--base", "main", "--format", "json");

        // StubWorkspace names the directory as the root, so git itself finds no repository: XPD024.
        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Equal(CheckOutcome.Error, Read(output).Outcome);
    }

    [Fact]
    public void AnInvalidHeadConfigExits2()
    {
        TempGitRepo repo = NewRepo();
        repo.Commit("base", ("README.md", "# repo"));
        repo.Commit("head", (".xping.yml", InvalidConfig));

        var (exitCode, output, error) = Check(repo.Root, "--base", "HEAD~1", "--format", "json");

        Assert.Equal(ExitCodes.InputError, exitCode);
        CheckResult result = Read(output);
        Assert.Equal([DiagnosticCodes.ConfigInvalid], Codes(result));
        Assert.Null(result.Policy);
        Assert.Contains(".xping.yml:3:1: unknown key 'polcy' at the root; did you mean 'policy'?", error, StringComparison.Ordinal);
    }

    [Fact]
    public void ConfigComesFromTheCommitsNotTheWorkingTree()
    {
        (TempGitRepo repo, _, _) = Weakened();

        // An uncommitted file that turns everything off is never read.
        repo.Write(".xping.yml", "schemaVersion: \"1.0\"\npolicy:\n  default: off\n");

        var (exitCode, output, _) = Check(repo.Root, "--base", "main", "--format", "json");

        Assert.Equal(ExitCodes.Blocked, exitCode);
        Assert.Equal(CheckOutcome.Block, Read(output).Outcome);
    }

    [Fact]
    public void ANestedConfigInTheHeadCommitIsXPD011()
    {
        TempGitRepo repo = NewRepo();
        repo.Commit("base", ("README.md", "# repo"));
        repo.Commit("head", ("legacy/.xping.yml", InvalidConfig));

        var (exitCode, output, _) = Check(repo.Root, "--base", "HEAD~1", "--format", "json");

        Assert.Equal(ExitCodes.Success, exitCode);
        Diagnostic ignored = Assert.Single(Read(output).Diagnostics, d => d.Code == DiagnosticCodes.ConfigFileIgnored);
        Assert.Equal("legacy/.xping.yml", ignored.File);
    }

    [Fact]
    public void AShallowCloneWithoutTheBaseExits2()
    {
        (TempGitRepo origin, string baseSha, string head) = Weakened();
        TempGitRepo clone = TempGitRepo.ShallowCloneOf(origin, head);
        _cleanup.Add(clone);

        var (exitCode, output, _) = Check(clone.Root, "--base", baseSha, "--format", "json");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains(DiagnosticCodes.DiffBaseNotFound, Codes(Read(output)));
    }

    [Fact]
    public void NoContextNeverFetches()
    {
        (TempGitRepo origin, string baseSha, string head) = Weakened();
        TempGitRepo clone = TempGitRepo.ShallowCloneOf(origin, head);
        _cleanup.Add(clone);

        Check(clone.Root, "--base", baseSha, "--format", "json");

        // §3: AllowFetch is false without a context, so the base is still missing and the clone still shallow.
        Assert.False(clone.Has(baseSha));
        Assert.True(clone.IsShallow());
    }

    [Fact]
    public void AnUnwritableOutputAfterABlockExits2()
    {
        (TempGitRepo repo, _, _) = Weakened();
        using var directory = new TempDirectory();
        directory.Write("blocker", "a file");
        string path = Path.Combine(directory.Path, "blocker", "result.json");

        var (exitCode, _, error) = Check(repo.Root, "--base", "main", "--format", "json", "--output", path);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("cannot write", error, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInternalErrorStillPrintsTheResultsOtherDiagnostics()
    {
        (TempGitRepo repo, _, _) = Weakened();
        repo.Commit("nested", ("legacy/.xping.yml", InvalidConfig));

        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = TestCli.Run(
            ["check", "--base", "main", "--format", "json"],
            output,
            error,
            configureServices: services => services
                .AddSingleton<Hosting.IWorkspace>(new StubWorkspace(repo.Root))
                .AddSingleton(new AnalyzerSet(CheckAnalyzers.Analyzers, CheckAnalyzers.Readers) { MarkerReaders = [new BrokenMarkerReader()] }));

        // XPD011 is in the result and on stderr; XPD018 is on stderr once, as XpingApp's line.
        Assert.Equal(ExitCodes.InternalError, exitCode);
        Assert.Equal([DiagnosticCodes.ConfigFileIgnored, DiagnosticCodes.InternalError], Codes(Read(output.ToString())));
        string stderr = error.ToString();
        Assert.Contains("legacy/.xping.yml", stderr, StringComparison.Ordinal);
        Assert.Contains("xping: internal error: broken marker reader", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("XPD018", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInternalErrorAfterTheRulesKeepsTheirDiagnostics()
    {
        (TempGitRepo repo, _, _) = Weakened();
        string[] args = ["check", "--base", "main", "--format", "json", "--verbose"];
        string[] expected = [.. Codes(Read(Check(repo.Root, args[1..]).Output)), DiagnosticCodes.InternalError];

        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = TestCli.Run(
            args,
            output,
            error,
            configureServices: services => services
                .AddSingleton<Hosting.IWorkspace>(new StubWorkspace(repo.Root))
                .AddSingleton<ILoggerProvider>(new ThrowingStageLoggerProvider()));

        // §6.2 and §4.7: the evaluation ran, so its diagnostics (the rules' and policy's) stay in
        // the error result, not only the diff's.
        Assert.Equal(ExitCodes.InternalError, exitCode);
        Assert.Equal(expected.Order(StringComparer.Ordinal), Codes(Read(output.ToString())).Order(StringComparer.Ordinal));
        Assert.Contains("stage log failed", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void StageTimingsAreInTheVerboseLog()
    {
        (TempGitRepo repo, _, _) = Weakened();

        var (_, output, error) = Check(repo.Root, "--base", "main", "--format", "json", "--verbose");

        CheckResult result = Read(output);
        string[] lines = error.ReplaceLineEndings("\n").Split('\n');
        string[] stageLines = [.. lines.Where(line => line.StartsWith("stage ", StringComparison.Ordinal))];
        Assert.Equal(
            result.Timing!.Stages.Select(stage => $"stage {stage.Name} {Xping.Cli.Check.CheckPipeline.Milliseconds(stage.DurationMs)} ms"),
            stageLines);
        Assert.Contains(lines, line => line.StartsWith("XP001 ran ", StringComparison.Ordinal) && line.EndsWith(" ms, 1 finding", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("XP005 skipped ", StringComparison.Ordinal));

        // Rule lines come after the stage totals (§7.2).
        Assert.True(Array.FindLastIndex(lines, line => line.StartsWith("stage ", StringComparison.Ordinal))
            < Array.FindIndex(lines, line => line.StartsWith("XP001 ", StringComparison.Ordinal)));
    }

    [Fact]
    public void TheSameInputsGiveTheSameBytes()
    {
        (TempGitRepo repo, _, _) = Weakened();

        string first = Comparable(Check(repo.Root, "--base", "main", "--format", "json").Output);
        string second = Comparable(Check(repo.Root, "--base", "main", "--format", "json").Output);

        Assert.Equal(first, second);

        static string Comparable(string json)
        {
            using var stream = new MemoryStream();
            CheckResultJson.Write(CheckResultJson.ForComparison(Read(json)), stream);
            return Encoding.UTF8.GetString(stream.ToArray());
        }
    }

    // Throws on the first rules-stage log line, which CheckPipeline writes after CheckEvaluation
    // returns; once only, so the error result's own stage log goes through.
    private sealed class ThrowingStageLoggerProvider : ILoggerProvider
    {
        private int _thrown;

        public ILogger CreateLogger(string categoryName) => new ThrowingStageLogger(this);

        public void Dispose()
        {
        }

        private sealed class ThrowingStageLogger(ThrowingStageLoggerProvider provider) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                ArgumentNullException.ThrowIfNull(formatter);
                if (formatter(state, exception).StartsWith("stage rules ", StringComparison.Ordinal)
                    && Interlocked.Exchange(ref provider._thrown, 1) == 0)
                    throw new InvalidOperationException("stage log failed");
            }
        }
    }

    // Throws while the fingerprint search is built, after XPD011 is recorded: a bug, not an XPD030.
    private sealed class BrokenMarkerReader : IFingerprintMarkerReader
    {
        public IReadOnlyList<string> Languages => throw new InvalidOperationException("broken marker reader");

        public IReadOnlyList<MarkedTest> Read(SourceFile file, CancellationToken cancellationToken) => [];
    }
}
