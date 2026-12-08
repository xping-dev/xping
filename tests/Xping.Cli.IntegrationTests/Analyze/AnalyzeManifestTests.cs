// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xping.Cli.Analysis;
using Xping.Cli.Commands;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Results;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests.Analyze;

/// <summary><c>xping analyze --manifest</c> over real git repositories (Spec 027 §4, §6.2, §6.3, §7, §8).</summary>
public sealed class AnalyzeManifestTests : IDisposable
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

    private readonly TempDirectory _study = new();
    private readonly List<IDisposable> _cleanup = [];
    private readonly TempGitRepo _origin;

    public AnalyzeManifestTests()
    {
        // The study layout: clones/<name> next to the manifest, results under out/.
        Clone = Path.Combine(_study.Path, "clones", "cart");
        _origin = TempGitRepo.Init();
        _origin.Commit("base", ("src/Cart.cs", Production), ("tests/CartTests.cs", Tests));
        _origin.Run("checkout", "-q", "-b", "feature");
        _origin.Commit("change", ("tests/CartTests.cs", ChangedTests));
        _origin.Run("checkout", "-q", "main");
        _origin.Run("clone", "-q", "--no-checkout", _origin.Root, Clone);
        Output = Path.Combine(_study.Path, "out");
        Facts = Path.Combine(_study.Path, "facts");
    }

    private string Clone { get; }

    private string Output { get; }

    private string Facts { get; }

    public void Dispose()
    {
        foreach (IDisposable item in _cleanup)
            item.Dispose();
        _origin.Dispose();
        _study.Dispose();
    }

    private static string Tuple(string id, string repo = "clones/cart", string baseRev = "origin/main", string head = "origin/feature", string extra = "") =>
        $$"""{"id":"{{id}}","repo":{{JsonSerializer.Serialize(repo)}},"base":"{{baseRev}}","head":"{{head}}"{{extra}}}""";

    private string Manifest(params string[] lines) =>
        _study.Write("manifest.jsonl", string.Join('\n', lines) + "\n");

    private (int ExitCode, string Output, string Error) RunManifest(string manifest, params string[] more) =>
        RunManifestTo(manifest, Output, more);

    private static (int ExitCode, string Output, string Error) RunManifestTo(string manifest, string output, params string[] more) =>
        Analyzer.Run(["--manifest", manifest, "--output", output, .. more]);

    private string ResultText(string id) => File.ReadAllText(Path.Combine(Output, id + ".json"));

    private CheckResult Result(string id) => Analyzer.Read(ResultText(id));

    private static string[] Codes(CheckResult result) => [.. result.Diagnostics.Select(d => d.Code)];

    private string[] LeftoverTempFiles() =>
        [.. new[] { Output, Facts }.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "*.tmp"))];

    [Fact]
    public void EveryTupleGetsAResultAndALine()
    {
        string manifest = Manifest(Tuple("one"), "", Tuple("two", extra: ""","agent":true"""));

        var (exitCode, output, error) = RunManifest(manifest);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(error);
        Assert.Equal("one pass 1 findings\ntwo pass 1 findings\n2 tuples: 2 pass, 0 warn, 0 block, 0 error, 0 skipped\n", output.ReplaceLineEndings("\n"));
        CheckResult one = Result("one");
        Assert.Equal(CheckMode.Batch, one.Mode);
        Assert.Equal("origin/main", one.Inputs.Base!.Ref);
        Assert.Equal(new ChangeCounts(1, 1), one.Inputs.Changes);
        Assert.Equal(Authorship.Agent, Result("two").Policy!.Authorship);
        Assert.Empty(LeftoverTempFiles());
    }

    [Fact]
    public void AMissingCommitIsATupleErrorAndTheRunGoesOn()
    {
        string manifest = Manifest(Tuple("gone", head: new string('0', 40)), Tuple("fine"));

        var (exitCode, output, error) = RunManifest(manifest);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Empty(error);
        Assert.Contains("gone error 0 findings", output, StringComparison.Ordinal);
        Assert.Contains("2 tuples: 1 pass, 0 warn, 0 block, 1 error, 0 skipped", output, StringComparison.Ordinal);
        CheckResult gone = Result("gone");
        Assert.Equal(ExitCodes.InputError, gone.ExitCode);
        Assert.Equal([DiagnosticCodes.DiffBaseNotFound], Codes(gone));
        Assert.Equal(CheckOutcome.Pass, Result("fine").Outcome);
    }

    [Fact]
    public void AMissingRepoIsATupleError()
    {
        string manifest = Manifest(Tuple("gone", repo: "clones/gone"));
        using TempDirectory elsewhere = new();

        var (exitCode, _, _) = Analyzer.Run(["--manifest", manifest, "--output", Output], currentDirectory: _study.Path);
        string first = ResultText("gone");
        var (_, _, _) = Analyzer.Run(["--manifest", manifest, "--output", Output], currentDirectory: elsewhere.Path);
        string second = ResultText("gone");

        Assert.Equal(ExitCodes.Success, exitCode);
        Diagnostic diagnostic = Assert.Single(Result("gone").Diagnostics);
        Assert.Equal(DiagnosticCodes.WorkspaceUnavailable, diagnostic.Code);
        Assert.Contains("'clones/gone'", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(_study.Path, first, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Analyzer.Comparable(first), Analyzer.Comparable(second));
    }

    [Fact]
    public void AnInvalidHeadConfigIsATupleError()
    {
        TempGitRepo repo = TempGitRepo.Init();
        _cleanup.Add(repo);
        repo.Commit("base", ("tests/CartTests.cs", Tests));
        repo.Run("checkout", "-q", "-b", "feature");
        repo.Commit("change", ("tests/CartTests.cs", ChangedTests), (".xping.yml", "schemaVersion: \"1.0\"\npolcy: {}\n"));
        string manifest = Manifest(Tuple("bad-config", repo: repo.Root, baseRev: "main", head: "feature"));

        var (exitCode, _, _) = RunManifest(manifest);

        Assert.Equal(ExitCodes.Success, exitCode);
        CheckResult result = Result("bad-config");
        Assert.Equal(ExitCodes.InputError, result.ExitCode);
        Assert.Contains(DiagnosticCodes.ConfigInvalid, Codes(result));
    }

    [Theory]
    [InlineData("extensions.partialClone", "origin")]
    [InlineData("remote.origin.promisor", "true")]
    public void APartialCloneIsRefused(string key, string value)
    {
        RunGit(Clone, "config", key, value);
        string manifest = Manifest(Tuple("partial"));

        var (exitCode, _, _) = RunManifest(manifest);
        var (singleExit, single, _) = Analyzer.Run(["--repo", Clone, "--base", "origin/main", "--head", "origin/feature", "--format", "json"]);

        Assert.Equal(ExitCodes.Success, exitCode);
        CheckResult result = Result("partial");
        Assert.Equal(ExitCodes.InputError, result.ExitCode);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.PartialCloneRefused, diagnostic.Code);
        Assert.Contains("'clones/cart'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(ExitCodes.InputError, singleExit);
        Assert.Equal([DiagnosticCodes.PartialCloneRefused], Codes(Analyzer.Read(single)));
    }

    [Fact]
    public void APromisorRemoteSetToFalseIsNotPartial()
    {
        RunGit(Clone, "config", "remote.origin.promisor", "false");

        var (exitCode, _, _) = RunManifest(Manifest(Tuple("full")));

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(CheckOutcome.Pass, Result("full").Outcome);
    }

    [Fact]
    public void NothingIsFetched()
    {
        TempGitRepo origin = TempGitRepo.Init();
        _cleanup.Add(origin);
        origin.Run("config", "uploadpack.allowFilter", "true");
        origin.Commit("base", ("tests/CartTests.cs", Tests));
        origin.Run("checkout", "-q", "-b", "feature");
        origin.Commit("change", ("tests/CartTests.cs", ChangedTests));
        string partial = Path.Combine(_study.Path, "clones", "partial");
        origin.Run("clone", "-q", "--filter=blob:none", "--no-checkout", origin.Url, partial);
        string packs = Path.Combine(partial, ".git", "objects", "pack");
        string[] before = [.. Directory.GetFiles(packs).Order(StringComparer.Ordinal)];

        var (exitCode, _, _) = RunManifest(Manifest(Tuple("partial", repo: "clones/partial")));

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal([DiagnosticCodes.PartialCloneRefused], Codes(Result("partial")));
        Assert.Equal(before, Directory.GetFiles(packs).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AnInternalErrorInOneTupleExits70AfterTheRest()
    {
        TempGitRepo repo = TempGitRepo.Init();
        _cleanup.Add(repo);
        repo.Commit("base", ("tests/BoomTests.cs", Tests));
        repo.Run("checkout", "-q", "-b", "feature");
        repo.Commit("change", ("tests/BoomTests.cs", ChangedTests));
        string manifest = Manifest(Tuple("boom", repo: repo.Root, baseRev: "main", head: "feature"), Tuple("after"));

        var (exitCode, output, _) = Analyzer.Run(
            ["--manifest", manifest, "--output", Output],
            configure: services => services.AddSingleton(new AnalyzerSet([new BrokenAnalyzer(null)], CheckAnalyzers.Readers)));

        Assert.Equal(ExitCodes.InternalError, exitCode);
        CheckResult boom = Result("boom");
        Assert.Equal(CheckOutcome.Error, boom.Outcome);
        Assert.Equal(ExitCodes.InternalError, boom.ExitCode);
        Assert.Equal([DiagnosticCodes.InternalError], Codes(boom));
        Assert.Equal(CheckOutcome.Pass, Result("after").Outcome);
        Assert.Contains("2 tuples: 1 pass, 0 warn, 0 block, 1 error, 0 skipped", output, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInternalErrorAfterTheAnalysisKeepsTheDump()
    {
        string manifest = Manifest(Tuple("late"));

        var (exitCode, _, _) = Analyzer.Run(
            ["--manifest", manifest, "--output", Output, "--facts", Facts],
            configure: services => services.AddSingleton<TimeProvider>(new EvaluationBreakingTime()));

        Assert.Equal(ExitCodes.InternalError, exitCode);
        CheckResult late = Result("late");
        Assert.Equal(ExitCodes.InternalError, late.ExitCode);
        Assert.Equal([DiagnosticCodes.InternalError], Codes(late));
        Assert.True(File.Exists(Path.Combine(Facts, "late.facts.json")));
        Assert.True(File.Exists(Path.Combine(Facts, "late.pairs.json")));
    }

    [Fact]
    public void AnInvalidManifestIsExit2AndRunsNothing()
    {
        string manifest = Manifest(Tuple("ok"), """{"id":"ok","repo":"r","base":"a","head":"b"}""");

        var (exitCode, output, error) = RunManifest(manifest);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Empty(output);
        Assert.Contains("XPD045", error, StringComparison.Ordinal);
        Assert.Contains(":2: ", error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public void ManifestOrderDoesNotChangeAnyResult()
    {
        string[] ids = ["a", "b", "c"];
        string[] lines = [Tuple("a"), Tuple("b", head: "origin/main"), Tuple("c", extra: ""","agent":true""")];
        var (_, _, _) = RunManifest(Manifest(lines));
        Dictionary<string, string> first = ids.ToDictionary(id => id, id => Analyzer.Comparable(ResultText(id)));
        Directory.Delete(Output, recursive: true);

        var (_, _, _) = RunManifest(Manifest([.. lines.Reverse()]));

        foreach ((string id, string text) in first)
            Assert.Equal(text, Analyzer.Comparable(ResultText(id)));
    }

    [Fact]
    public void TheSameManifestTwiceGivesTheSameBytes()
    {
        string manifest = Manifest(Tuple("a"), Tuple("b", extra: ""","title":"Speed up the cart","description":"Drops a slow assertion." """));
        var (_, _, _) = RunManifest(manifest, "--facts", Facts);
        string[] files = [.. Directory.GetFiles(Facts).Order(StringComparer.Ordinal)];
        Dictionary<string, byte[]> dumps = files.ToDictionary(f => f, File.ReadAllBytes);
        string[] results = [Analyzer.Comparable(ResultText("a")), Analyzer.Comparable(ResultText("b"))];

        var (_, _, _) = RunManifest(manifest, "--facts", Facts);

        Assert.Equal(4, files.Length);
        foreach (string file in files)
            Assert.Equal(dumps[file], File.ReadAllBytes(file));
        string[] again = [Analyzer.Comparable(ResultText("a")), Analyzer.Comparable(ResultText("b"))];
        Assert.Equal(results, again);
    }

    [Fact]
    public void SkipExistingSkipsCompleteResults()
    {
        string manifest = Manifest(Tuple("a"), Tuple("b"));
        var (_, _, _) = RunManifest(manifest);
        DateTime written = File.GetLastWriteTimeUtc(Path.Combine(Output, "a.json"));
        File.Delete(Path.Combine(Output, "b.json"));

        var (exitCode, output, _) = RunManifest(manifest, "--skip-existing");

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal("a skipped\nb pass 1 findings\n2 tuples: 1 pass, 0 warn, 0 block, 0 error, 1 skipped\n", output.ReplaceLineEndings("\n"));
        Assert.Equal(written, File.GetLastWriteTimeUtc(Path.Combine(Output, "a.json")));
        Assert.True(File.Exists(Path.Combine(Output, "b.json")));
    }

    [Fact]
    public void SkipExistingRerunsErrorsAndMissingDumps()
    {
        // First run: "broken" points at a repo that isn't there yet, "plain" runs without --facts.
        string later = Path.Combine(_study.Path, "clones", "later");
        string manifest = Manifest(Tuple("broken", repo: "clones/later"), Tuple("plain"));
        var (_, _, _) = RunManifest(manifest);
        Assert.Equal(CheckOutcome.Error, Result("broken").Outcome);

        RunGit(_study.Path, "clone", "-q", "--no-checkout", Clone, later);
        RunGit(later, "fetch", "-q", "origin", "refs/remotes/origin/*:refs/remotes/origin/*");
        var (exitCode, output, _) = RunManifest(manifest, "--skip-existing", "--facts", Facts);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Contains("broken pass 1 findings", output, StringComparison.Ordinal);
        Assert.Contains("plain pass 1 findings", output, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(Facts, "plain.facts.json")));
        Assert.True(File.Exists(Path.Combine(Facts, "plain.pairs.json")));
    }

    [Fact]
    public void ATempFileIsNeverTakenForAResult()
    {
        string manifest = Manifest(Tuple("a"));
        var (_, _, _) = RunManifest(manifest);
        string result = Path.Combine(Output, "a.json");
        File.Move(result, result + ".12345.tmp");

        var (_, output, _) = RunManifest(manifest, "--skip-existing");

        Assert.Contains("a pass 1 findings", output, StringComparison.Ordinal);
        Assert.True(File.Exists(result));
    }

    [Fact]
    public void FactsAreWrittenBeforeTheResult()
    {
        // A directory where the result goes: the dump is renamed into place, the result can't be.
        Directory.CreateDirectory(Path.Combine(Output, "a.json"));
        string manifest = Manifest(Tuple("a"), Tuple("never"));

        var (exitCode, output, error) = RunManifest(manifest, "--facts", Facts);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("XPD046 cannot write ", error, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(Facts, "a.facts.json")));
        Assert.True(File.Exists(Path.Combine(Facts, "a.pairs.json")));
        Assert.False(File.Exists(Path.Combine(Output, "never.json")));
        Assert.DoesNotContain("tuples:", output, StringComparison.Ordinal);
        Assert.Empty(LeftoverTempFiles());

        // The resume runs it again.
        Directory.Delete(Path.Combine(Output, "a.json"));
        var (_, resumed, _) = RunManifest(manifest, "--facts", Facts, "--skip-existing");
        Assert.Contains("a pass 1 findings", resumed, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnwritableOutputIsXPD046()
    {
        File.WriteAllText(Output, "a file, not a directory");

        var (exitCode, output, error) = RunManifest(Manifest(Tuple("a")));

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Empty(output);
        Assert.StartsWith("XPD046 cannot write ", error, StringComparison.Ordinal);
    }

    [Fact]
    public void CancellingDeletesTheTempFiles()
    {
        TempGitRepo repo = TempGitRepo.Init();
        _cleanup.Add(repo);
        repo.Commit("base", ("tests/CancelTests.cs", Tests));
        repo.Run("checkout", "-q", "-b", "feature");
        repo.Commit("change", ("tests/CancelTests.cs", ChangedTests));
        string manifest = Manifest(Tuple("first"), Tuple("cancelled", repo: repo.Root, baseRev: "main", head: "feature"), Tuple("never"));
        using CancellationTokenSource cancellation = new();

        var (exitCode, _, _) = Analyzer.Run(
            ["--manifest", manifest, "--output", Output, "--facts", Facts],
            configure: services => services.AddSingleton(new AnalyzerSet([new BrokenAnalyzer(cancellation)], CheckAnalyzers.Readers)),
            cancelKeys: new CancelKeyHandler(cancellation));

        Assert.Equal(ExitCodes.Cancelled, exitCode);
        Assert.True(File.Exists(Path.Combine(Output, "first.json")));
        Assert.False(File.Exists(Path.Combine(Output, "cancelled.json")));
        Assert.False(File.Exists(Path.Combine(Output, "never.json")));
        Assert.Empty(LeftoverTempFiles());
    }

    [Fact]
    public void ACancelAfterTheTempFileIsWrittenDeletesIt()
    {
        Directory.CreateDirectory(Output);
        string target = Path.Combine(Output, "a.json");
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => AnalyzeCommand.WriteAtomically(target, [1, 2, 3], cancellation.Token));

        Assert.False(File.Exists(target));
        Assert.Empty(LeftoverTempFiles());
    }

    [Fact]
    public void AnInvalidOutputPathIsXPD046()
    {
        var (exitCode, output, error) = RunManifestTo(Manifest(Tuple("a")), "out\0x");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Empty(output);
        Assert.StartsWith("XPD046 cannot write ", error, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInvalidManifestPathIsXPD045()
    {
        var (exitCode, output, error) = Analyzer.Run(["--manifest", "m\0.jsonl", "--output", Output]);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Empty(output);
        Assert.StartsWith("XPD045 ", error, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSingleFormDropsAnOlderDumpOnATupleError()
    {
        string dump = Path.Combine(_study.Path, "dump");
        var (_, _, _) = Analyzer.Run(["--repo", Clone, "--base", "origin/main", "--head", "origin/feature", "--facts", dump]);
        Assert.True(File.Exists(Path.Combine(dump, "facts.json")));

        var (exitCode, _, _) = Analyzer.Run(["--repo", Clone, "--base", "origin/main", "--head", new string('0', 40), "--facts", dump]);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.False(File.Exists(Path.Combine(dump, "facts.json")));
        Assert.False(File.Exists(Path.Combine(dump, "pairs.json")));
    }

    [Fact]
    public void TheFactsDumpRoundTrips()
    {
        var (_, _, _) = RunManifest(Manifest(Tuple("a")), "--facts", Facts);
        string written = File.ReadAllText(Path.Combine(Facts, "a.facts.json"));

        ChangeSetFacts facts = FactsJson.Read(written);

        Assert.Equal(written, FactsJson.Write(facts));
        Assert.Single(facts.Files);
    }

    [Fact]
    public void TheSingleFormWritesItsDump()
    {
        string dump = Path.Combine(_study.Path, "dump");

        var (exitCode, output, _) = Analyzer.Run(
            ["--repo", Clone, "--base", "origin/main", "--head", "origin/feature", "--format", "json", "--facts", dump]);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(CheckOutcome.Pass, Analyzer.Read(output).Outcome);
        Assert.True(File.Exists(Path.Combine(dump, "facts.json")));
        Assert.True(File.Exists(Path.Combine(dump, "pairs.json")));
    }

    [Fact]
    public void PairsListChangesAndCandidates()
    {
        string folder = RepositoryPaths.Combine("samples", "batch", "renamed-reformatted");
        TempGitRepo repo = TempGitRepo.Init();
        _cleanup.Add(repo);
        BatchFixtureTests.CommitTree(repo, Path.Combine(folder, "base"), "base");
        repo.Run("checkout", "-q", "-b", "head");
        BatchFixtureTests.CommitTree(repo, Path.Combine(folder, "head"), "head");

        var (_, _, _) = RunManifest(Manifest(Tuple("renamed", repo: repo.Root, baseRev: "main", head: "head")), "--facts", Facts);
        string pairs = File.ReadAllText(Path.Combine(Facts, "renamed.pairs.json"));

        using JsonDocument document = JsonDocument.Parse(pairs);
        JsonElement root = document.RootElement;
        Assert.Equal(1, root.GetProperty("pairsVersion").GetInt32());
        JsonElement[] changes = [.. root.GetProperty("changes").EnumerateArray()];
        Assert.Equal(2, changes.Length);
        Assert.All(changes, change =>
        {
            Assert.Equal("renamed", change.GetProperty("kind").GetString());
            Assert.Equal("body", change.GetProperty("pairedBy").GetString());
            Assert.True(change.GetProperty("isPrimary").GetBoolean());
            Assert.Equal(0, change.GetProperty("ambiguousWith").GetArrayLength());
            Assert.True(change.GetProperty("old").TryGetProperty("span", out _));
        });
        Assert.Contains(root.GetProperty("candidates").EnumerateArray(), c => c.GetProperty("outcome").GetString() == "paired");
        Assert.Equal(JsonValueKind.Array, root.GetProperty("diagnostics").ValueKind);
        Assert.EndsWith("}\n", pairs, StringComparison.Ordinal);
        Assert.DoesNotContain("null", pairs, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", pairs, StringComparison.Ordinal);
    }

    // Through the origin's runner, so the test repos never see the developer's own git config.
    private void RunGit(string directory, params string[] args) => _origin.Run(["-C", directory, .. args]);

    /// <summary>
    /// Reads a file whose name holds "Boom" into facts the pipeline can't use (an internal error
    /// outside the per-file isolation), and cancels the run on a file whose name holds "Cancel".
    /// Delegates everything else to the C# analyzer.
    /// </summary>
    private sealed class BrokenAnalyzer(CancellationTokenSource? cancellation) : IStaticAnalyzer
    {
        private static readonly IStaticAnalyzer Real = CheckAnalyzers.Analyzers[0];

        public IReadOnlyList<string> Languages => Real.Languages;

        public FileFacts Analyze(SourceFilePair file, CancellationToken cancellationToken)
        {
            if (file.Path.Contains("Boom", StringComparison.Ordinal))
                return StaticAnalysis.NotAnalyzed(file, NotAnalyzedReason.ParseError) with { Diagnostics = null! };

            if (cancellation is not null && file.Path.Contains("Cancel", StringComparison.Ordinal))
            {
                cancellation.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return Real.Analyze(file, cancellationToken);
        }
    }

    /// <summary>
    /// Throws when the rules stage reads the clock: a bug after §5.4 step 1, once the facts exist,
    /// which no analyzer can cause (the pipeline isolates them).
    /// </summary>
    private sealed class EvaluationBreakingTime : TimeProvider
    {
        public override long GetTimestamp() =>
            new System.Diagnostics.StackTrace().GetFrames().Any(frame => frame.GetMethod()?.DeclaringType == typeof(CheckEvaluation))
                ? throw new InvalidOperationException("A bug in the evaluation.")
                : System.GetTimestamp();
    }
}
