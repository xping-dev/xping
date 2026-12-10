// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Xping.Cli.IntegrationTests.Check;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Reporters;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests.Stats;

/// <summary><c>xping stats</c> end to end (Spec 083 §12.2) over a developer's clone.</summary>
public sealed partial class StatsTests : IDisposable
{
    private const string Marker = "zq7";

    private static readonly string[] Formats = ["text", "json"];

    private readonly StatsRepo _repo = new();
    private readonly TempDirectory _temp = new();

    public void Dispose()
    {
        _repo.Dispose();
        _temp.Dispose();
    }

    // ---- Breakdown acceptance ----

    [Fact]
    public void AFixtureHistoryGivesTheExpectedTotals()
    {
        _repo.Config($"schemaVersion: \"1.0\"\nhistory:\n  ref: {StatsRepo.HistoryRef}\n");
        _repo.FetchHistory(StatsRepo.Fixture());

        StatsRun text = _repo.Stats();
        StatsRun json = _repo.Stats("--format", "json");

        Assert.Equal(ExitCodes.Success, text.ExitCode);
        Assert.Equal(Golden("history.txt"), Comparable(text.Output));
        Assert.Equal(string.Empty, text.Error);
        Assert.Equal(ExitCodes.Success, json.ExitCode);
        Assert.Equal(Golden("history.json"), Comparable(json.Output));
    }

    [Fact]
    public void TheOutputHasNoIdentifyingStrings()
    {
        SortedDictionary<string, byte[]> fixture = StatsRepo.Fixture();
        string historyCommit = _repo.FetchHistory(fixture);

        string[] outputs =
        [
            .. Formats.Select(format =>
            {
                StatsRun run = _repo.Stats("--history-ref", StatsRepo.HistoryRef, "--format", format);
                Assert.Equal(ExitCodes.Success, run.ExitCode);
                return run.Output;
            }),
        ];

        // The fixture names everything with the marker; it must be there, or this test proves nothing.
        string all = string.Concat(fixture.Values.Select(Encoding.UTF8.GetString));
        Assert.Contains(Marker, all, StringComparison.OrdinalIgnoreCase);

        string[] shas = [.. Shas(all).Append(historyCommit).Append(_repo.Clone.Head()).Distinct(StringComparer.Ordinal)];
        string[] runIds = [.. RunIdPattern().Matches(all).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal)];
        Assert.NotEmpty(shas);
        Assert.NotEmpty(runIds);
        foreach (string output in outputs)
        {
            Assert.DoesNotContain(Marker, output, StringComparison.OrdinalIgnoreCase);
            Assert.All(shas, sha => Assert.DoesNotContain(sha[..7], output, StringComparison.OrdinalIgnoreCase));
            Assert.All(runIds, id => Assert.DoesNotMatch($@"(?<![0-9A-Za-z]){Regex.Escape(id)}(?![0-9A-Za-z])", output));
        }
    }

    [Fact]
    public void StatsMakesNoNetworkCall()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("The recording git is a shell script.");
            return;
        }

        _repo.FetchHistory(StatsRepo.Fixture());
        _repo.Clone.Run("remote", "set-url", "origin", Path.Combine(_temp.Path, "no-such-origin-" + Marker));
        string log = Path.Combine(_temp.Path, "git.log");
        GitRunner recording = new(RecordingGit(log));

        StatsRun run = _repo.Stats(["--history-ref", StatsRepo.HistoryRef], recording);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(0, _repo.Adapter.Calls);
        string[] calls = File.ReadAllLines(log);
        Assert.NotEmpty(calls);
        Assert.All(calls, call =>
        {
            Assert.StartsWith("1\t", call, StringComparison.Ordinal);
            string[] tokens = call.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            Assert.DoesNotContain(tokens, t => t is "fetch" or "ls-remote" or "push" or "remote");
        });
    }

    // ---- No usable history ----

    [Fact]
    public void AnUnexpectedFailureIsAnInternalError()
    {
        StatsRun run = _repo.Pipeline(history: new TestHistoryFactory(() => throw new InvalidOperationException("the store broke")));

        Assert.Equal(ExitCodes.InternalError, run.ExitCode);
        Assert.Equal([DiagnosticCodes.InternalError], run.Codes);
        Assert.Contains("System.InvalidOperationException: the store broke", run.Error, StringComparison.Ordinal);
        Assert.Equal(string.Empty, run.Output);
    }

    [Fact]
    public void NoLocalRefIsXPD071AndExit2()
    {
        StatsRun run = _repo.Pipeline();

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(string.Empty, run.Output);
        Assert.Equal([DiagnosticCodes.StatsHistoryUnavailable], run.Codes);
        Assert.Contains($"git fetch origin +refs/heads/{StatsRepo.HistoryRef}:refs/remotes/origin/{StatsRepo.HistoryRef}", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void ARefWithoutMetaIsXPD071()
    {
        _repo.Clone.Run("update-ref", "refs/remotes/origin/zq7-code", "refs/remotes/origin/main");

        StatsRun run = _repo.Pipeline("zq7-code");

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(string.Empty, run.Output);
        Assert.Equal([DiagnosticCodes.StatsHistoryUnavailable], run.Codes);
        Assert.Contains("is not Xping history (no meta.json)", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void ANewerMajorIsXPD014AndXPD071()
    {
        SortedDictionary<string, byte[]> fixture = StatsRepo.Fixture();
        fixture["meta.json"] = NewerMajor(fixture["meta.json"]);
        _repo.FetchHistory(fixture);

        StatsRun run = _repo.Pipeline();

        AssertUnreadable(run, DiagnosticCodes.HistoryVersionUnsupported);
    }

    [Fact]
    public void ANewerMajorChangeFileIsXPD014AndXPD071()
    {
        SortedDictionary<string, byte[]> fixture = StatsRepo.Fixture();
        string change = fixture.Keys.First(k => k.StartsWith("changes/", StringComparison.Ordinal));
        fixture[change] = NewerMajor(fixture[change]);
        _repo.FetchHistory(fixture);

        StatsRun run = _repo.Pipeline();

        AssertUnreadable(run, DiagnosticCodes.HistoryVersionUnsupported);
    }

    [Fact]
    public void AMissingBlobIsXPD042AndXPD071()
    {
        Assert.SkipUnless(GitAtLeast(2, 44), "GIT_NO_LAZY_FETCH needs git 2.44.");
        (TempGitRepo source, _) = _repo.CommitHistory(StatsRepo.Fixture());

        // The history branch reaches the clone blobless, as a partial clone fetches it.
        _repo.Clone.Run("remote", "add", "zq7-source", source.Url);
        _repo.Clone.Run("config", "core.repositoryformatversion", "1");
        _repo.Clone.Run("config", "remote.zq7-source.promisor", "true");
        _repo.Clone.Run("config", "remote.zq7-source.partialclonefilter", "blob:none");
        _repo.Clone.Run("config", "extensions.partialClone", "zq7-source");
        _repo.Clone.Run(
            "fetch", "-q", "--filter=blob:none", "--no-tags", "--no-write-fetch-head", "zq7-source",
            $"+refs/heads/main:refs/remotes/origin/{StatsRepo.HistoryRef}");

        StatsRun run = _repo.Pipeline();

        AssertUnreadable(run, DiagnosticCodes.HistoryUnavailable);
        Assert.Contains("--refetch", run.Error, StringComparison.Ordinal);
    }

    // ---- Skipped files ----

    [Fact]
    public void AnInvalidShardIsSkippedAndCounted()
    {
        SortedDictionary<string, byte[]> fixture = StatsRepo.Fixture();
        string shard = fixture.Keys.First(k => k.StartsWith("stats/tests/", StringComparison.Ordinal));
        fixture[shard] = "{\"schemaVersion\":\"1.0\",\"kind\":\"shard\",\"entries\":[{}]}\n"u8.ToArray();
        _repo.FetchHistory(fixture);

        StatsRun text = _repo.Pipeline();
        StatsRun json = _repo.Pipeline(format: ReportFormat.Json);

        Assert.Equal(ExitCodes.Success, text.ExitCode);
        Assert.Equal([DiagnosticCodes.HistoryFileInvalid], text.Codes);
        Assert.Contains(shard, text.Error, StringComparison.Ordinal);
        Assert.Contains("\nSkipped       1 unreadable history file (warnings on stderr)\n", text.Output, StringComparison.Ordinal);
        Assert.Equal(ExitCodes.Success, json.ExitCode);
        Assert.Equal(1, (int)JsonNode.Parse(json.Output)!["skippedFiles"]!);
    }

    // ---- Options and config ----

    [Fact]
    public void TheHistoryRefOptionWins()
    {
        _repo.Config("schemaVersion: \"1.0\"\nhistory:\n  ref: zq7-elsewhere\n");
        _repo.FetchHistory(StatsRepo.Fixture());

        StatsRun fromConfig = _repo.Stats();
        StatsRun fromOption = _repo.Stats("--history-ref", StatsRepo.HistoryRef);

        Assert.Equal(ExitCodes.InputError, fromConfig.ExitCode);
        Assert.Contains("origin/zq7-elsewhere", fromConfig.Error, StringComparison.Ordinal);
        Assert.Equal(ExitCodes.Success, fromOption.ExitCode);
        Assert.Equal(Golden("history.txt"), Comparable(fromOption.Output));
    }

    [Fact]
    public void AnInvalidWorkingTreeConfigExits2()
    {
        _repo.FetchHistory(StatsRepo.Fixture());
        _repo.Config(Check.CheckCiTests.InvalidConfig);

        StatsRun run = _repo.Pipeline();

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(string.Empty, run.Output);
        Assert.Contains(DiagnosticCodes.ConfigInvalid, run.Codes);
    }

    [Theory]
    [InlineData("main")]
    [InlineData(StatsRepo.WorkBranch)]
    public void AHistoryRefOnTheDefaultBranchExits2(string historyRef)
    {
        StatsRun run = _repo.Pipeline(historyRef);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(string.Empty, run.Output);
        Assert.Equal([DiagnosticCodes.HistoryRefRefused], run.Codes);
    }

    [Fact]
    public void FormatSarifIsAUsageError()
    {
        _repo.FetchHistory(StatsRepo.Fixture());

        StatsRun run = _repo.Stats("--history-ref", StatsRepo.HistoryRef, "--format", "sarif");

        Assert.Equal(ExitCodes.UsageError, run.ExitCode);
        Assert.Equal(string.Empty, run.Output);
    }

    [Fact]
    public void OutputGoesToTheFileOnly()
    {
        _repo.FetchHistory(StatsRepo.Fixture());
        string path = Path.Combine(_temp.Path, "new", "folder", "stats.json");

        StatsRun run = _repo.Stats("--history-ref", StatsRepo.HistoryRef, "--format", "json", "--output", path);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(string.Empty, run.Output);
        Assert.Equal(Golden("history.json"), Comparable(File.ReadAllText(path)));
        Assert.Equal([path], Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public void AnUnwritableOutputExits2()
    {
        _repo.FetchHistory(StatsRepo.Fixture());
        string file = Path.Combine(_temp.Path, "a-file");
        File.WriteAllText(file, "not a folder");

        StatsRun run = _repo.Pipeline(outputPath: Path.Combine(file, "stats.txt"));

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(string.Empty, run.Output);
        Assert.Equal([DiagnosticCodes.OutputUnwritable], run.Codes);
    }

    private static void AssertUnreadable(StatsRun run, string cause)
    {
        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(string.Empty, run.Output);
        Assert.Equal([cause, DiagnosticCodes.StatsHistoryUnavailable], run.Codes);
        Assert.Contains("can't be read; no totals printed.", run.Error, StringComparison.Ordinal);
    }

    // The version is this build's; the goldens say 0.0.0.
    private static string Comparable(string output) => output
        .Replace($"xping {XpingApp.Version}. ", "xping 0.0.0. ", StringComparison.Ordinal)
        .Replace($"\"version\": \"{XpingApp.Version}\"", "\"version\": \"0.0.0\"", StringComparison.Ordinal)
        .ReplaceLineEndings("\n");

    private static string Golden(string name) =>
        File.ReadAllText(RepositoryPaths.Combine("samples", "stats", name)).ReplaceLineEndings("\n");

    private static byte[] NewerMajor(byte[] file) =>
        Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(file).Replace("\"schemaVersion\":\"1.0\"", "\"schemaVersion\":\"2.0\"", StringComparison.Ordinal));

    private static IEnumerable<string> Shas(string text) => ShaPattern().Matches(text).Select(m => m.Value);

    // A git that logs GIT_NO_LAZY_FETCH and its arguments, then runs the real git.
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private string RecordingGit(string log)
    {
        string script = Path.Combine(_temp.Path, "recording-git");
        File.WriteAllText(
            script,
            $"#!/bin/sh\nprintf '%s\\t%s\\n' \"${{GIT_NO_LAZY_FETCH:-unset}}\" \"$*\" >> '{log}'\nexec git \"$@\"\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }

    private static bool GitAtLeast(int major, int minor)
    {
        string text = new GitRunner().Run(Path.GetTempPath(), ["version"], CancellationToken.None).FirstLine;
        string[] parts = text.Replace("git version ", string.Empty, StringComparison.Ordinal).Split(' ')[0].Split('.');
        Version installed = new(
            int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture),
            int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
        return installed >= new Version(major, minor);
    }

    [GeneratedRegex("[0-9a-f]{40}")]
    private static partial Regex ShaPattern();

    [GeneratedRegex("\"runId\":\"([0-9]+)\"")]
    private static partial Regex RunIdPattern();
}
