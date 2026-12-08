// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Cli.IntegrationTests.Analyze;
using Xping.Core;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Runs;
using Xping.History.Model;
using Xping.Providers;
using Xping.Testing;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.IntegrationTests.Check;

/// <summary>
/// The worked examples (Spec 038 §12.2): each <c>samples/check/&lt;case&gt;</c> becomes a repo with a
/// base and a head commit, results, a history branch and a pull request, and <c>check</c>'s result
/// must match <c>expected.json</c>. A failing case writes its actual result under
/// <c>artifacts/check/</c> to review; the explicit <see cref="RegenerateCheckExamples"/> rewrites the goldens.
/// </summary>
public sealed class CheckExampleTests
{
    // The commits' SHAs depend on the git object format, not on the case: placeholders keep the golden readable.
    private const string MergeBasePlaceholder = "<merge-base>";
    private const string HeadPlaceholder = "<head>";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Cases() =>
        [.. Directory.GetDirectories(RepositoryPaths.Combine("samples", "check")).Select(folder => Path.GetFileName(folder)!).Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task EachExampleMatchesItsGolden(string name)
    {
        Example example = await RunAsync(name);

        string expected = (await File.ReadAllTextAsync(Folder(name, "expected.json"), Ct)).ReplaceLineEndings("\n");
        if (!string.Equals(expected, example.Comparable, StringComparison.Ordinal))
        {
            string artifact = RepositoryPaths.Combine("artifacts", "check", name, "actual.json");
            Directory.CreateDirectory(Path.GetDirectoryName(artifact)!);
            await File.WriteAllTextAsync(artifact, example.Comparable, Ct);
        }

        Assert.Equal(expected, example.Comparable);

        // The exit code is the result's, and the pull request got its comment and summary.
        Assert.Equal(example.Run.Result.ExitCode, example.Run.ExitCode);
        Assert.Equal(1, example.Comments.Count("create"));
        Assert.True(example.Summarized);
    }

    [Fact]
    public async Task ProblemOneIsAWarnWithTheDurationBaseline()
    {
        Example example = await RunAsync("problem1-timeout");

        Assert.Equal(ExitCodes.Success, example.Run.ExitCode);
        Assert.Equal(CheckOutcome.Warn, example.Run.Result.Outcome);
        ReportedFinding timeout = Assert.Single(example.Run.Result.Findings, f => f.RuleId == "XP002");
        Assert.Equal(PolicyLevel.Warn, timeout.Level);
        Assert.Contains(timeout.Evidence, e => e.Kind == "durationBaseline");
        Assert.Equal(HistoryState.Available, example.Run.Result.Inputs.History!.State);
    }

    [Fact]
    public async Task ProblemTwoBlocksTheHollowedTest()
    {
        Example example = await RunAsync("problem2-hollowed");

        Assert.Equal(ExitCodes.Blocked, example.Run.ExitCode);
        Assert.Equal(CheckOutcome.Block, example.Run.Result.Outcome);
        Assert.All(example.Run.Result.Findings.Where(f => f.RuleId is "XP001" or "XP004"), f => Assert.Equal(PolicyLevel.Block, f.Level));
        Assert.Contains(example.Run.Result.Findings, f => f.RuleId == "XP001");
        Assert.Contains(example.Run.Result.Findings, f => f.RuleId == "XP004");
        Assert.Equal(PolicyLevel.Warn, Assert.Single(example.Run.Result.Findings, f => f.RuleId == "XP003").Level);
    }

    [Fact]
    public async Task ProblemThreeTriagesTwoFailures()
    {
        Example example = await RunAsync("problem3-triage");

        Assert.Equal(ExitCodes.Success, example.Run.ExitCode);
        Assert.Equal(CheckOutcome.Pass, example.Run.Result.Outcome);
        ReportedFinding[] triage = [.. example.Run.Result.Findings.Where(f => f.RuleId == "XP005")];
        Assert.Equal(2, triage.Length);
        Assert.All(triage, f => Assert.Equal(PolicyLevel.Info, f.Level));
        Assert.Equal(
            ["investigate", "rerun"],
            triage.SelectMany(f => f.Evidence).Where(e => e.Kind == "triageVerdict").Select(e => e.Data["verdict"].ToString()).Order(StringComparer.Ordinal));
    }

    [Fact(Explicit = true)]
    public async Task RegenerateCheckExamples()
    {
        foreach (string name in Cases())
            await File.WriteAllTextAsync(Folder(name, "expected.json"), (await RunAsync(name)).Comparable, Ct);
    }

    private static string Folder(string name, params string[] parts) =>
        RepositoryPaths.Combine(["samples", "check", name, .. parts]);

    private static async Task<Example> RunAsync(string name)
    {
        using TempGitRepo repo = TempGitRepo.Init();
        using HistoryBranch history = HistoryBranch.Create();
        using TempDirectory temp = new();

        string baseSha = BatchFixtureTests.CommitTree(repo, Folder(name, "base"), "base");
        repo.Run("checkout", "-q", "-b", "feature");
        string headSha = BatchFixtureTests.CommitTree(repo, Folder(name, "head"), "head");

        // Results as a test job leaves them: untracked files in the checkout.
        List<string> args = ["--format", "json"];
        string results = Folder(name, "results");
        if (Directory.Exists(results))
        {
            foreach (string file in Directory.GetFiles(results).Order(StringComparer.Ordinal))
            {
                string relative = "out/" + Path.GetFileName(file);
                repo.Write(relative, await File.ReadAllTextAsync(file, Ct));
                args.AddRange(["--results", relative]);
            }
        }

        await history.AppendAsync(HistoryRuns(history, await File.ReadAllTextAsync(Folder(name, "history.json"), Ct)), Ct);

        var comments = new FakeVcsProvider();
        string summary = Path.Combine(temp.Path, "summary.md");
        ProviderContext context = Context(await File.ReadAllTextAsync(Folder(name, "event.json"), Ct), baseSha, headSha);
        CheckRun run = CheckHarness.Run(
            repo.Root, args, [CheckHarness.Adapter(context, comments, summary)], new TestHistoryFactory(() => history.Store()));

        string comparable = CheckHarness.Comparable(run.Output)
            .Replace(baseSha, MergeBasePlaceholder, StringComparison.Ordinal)
            .Replace(headSha, HeadPlaceholder, StringComparison.Ordinal);
        // Checked here: the temp directory is gone once this returns.
        return new Example(run, comparable, comments, File.Exists(summary));
    }

    /// <summary>
    /// <c>history.json</c>: <c>runs</c> default-branch runs in one environment; run <c>i</c> gives each
    /// test <c>outcomes[i % n]</c> and <c>durationsMs[i % m]</c>.
    /// </summary>
    private static IEnumerable<RunFile> HistoryRuns(HistoryBranch history, string json)
    {
        const string path = "history.json";
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        string environment = root.GetProperty("environment").GetString()!;
        int runs = root.GetProperty("runs").GetInt32();
        var tests = root.GetProperty("tests").EnumerateArray()
            .Select(test => (
                Key: test.GetProperty("key").GetString()!,
                Outcomes: test.GetProperty("outcomes").EnumerateArray().Select(o => o.GetString()!).ToArray(),
                Durations: test.GetProperty("durationsMs").EnumerateArray().Select(d => d.GetDouble()).ToArray()))
            .ToArray();

        List<RunFile> files = [];
        for (int i = 0; i < runs; i++)
        {
            int run = i;
            files.Add(history.NewRun(
                environment,
                [
                    .. tests.Select(test =>
                    {
                        double ms = test.Durations[run % test.Durations.Length];
                        return test.Outcomes[run % test.Outcomes.Length] switch
                        {
                            "pass" => HistoryBranch.Pass(test.Key, ms),
                            "flaky" => HistoryBranch.Flaky(test.Key, ms),
                            "fail" => HistoryBranch.Fail(test.Key),
                            string other => throw new InvalidDataException($"{path}: unknown outcome '{other}'."),
                        };
                    }),
                ]));
        }

        return files;
    }

    /// <summary><c>event.json</c>: the pull request the fake provider reports, with the commits filled in.</summary>
    private static ProviderContext Context(string json, string baseSha, string headSha)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        JsonElement pr = root.GetProperty("pullRequest");
        string baseBranch = pr.GetProperty("baseBranch").GetString()!;
        return new ProviderContext
        {
            Provider = Enum.Parse<SessionCiProvider>(root.GetProperty("provider").GetString()!, ignoreCase: true),
            Event = Enum.Parse<RunEvent>(root.GetProperty("event").GetString()!, ignoreCase: true),
            ServerUrl = new Uri("https://github.com"),
            ApiUrl = new Uri("https://api.github.com"),
            Repository = root.GetProperty("repository").GetString(),
            RunId = root.GetProperty("runId").GetString(),
            RunAttempt = root.GetProperty("runAttempt").GetInt32(),
            CommitSha = headSha,
            Branch = root.GetProperty("branch").GetString(),
            DefaultBranch = root.GetProperty("defaultBranch").GetString(),
            DiffBase = new DiffBase(baseSha, baseBranch),
            PullRequest = new PullRequestRef
            {
                Number = pr.GetProperty("number").GetInt32(),
                BaseBranch = baseBranch,
                HeadBranch = pr.GetProperty("headBranch").GetString(),
                HeadSha = headSha,
                IsFork = pr.GetProperty("isFork").GetBoolean(),
                Title = pr.GetProperty("title").GetString(),
                Description = pr.GetProperty("description").GetString(),
            },
            Tokens = new TokenPresence(Api: true, HistoryWriter: false),
        };
    }

    private sealed record Example(CheckRun Run, string Comparable, FakeVcsProvider Comments, bool Summarized);
}
