// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.History.Model;
using Xping.Testing;
using Xping.Testing.Providers;

namespace Xping.Cli.IntegrationTests.Check.Local;

/// <summary><c>xping check --local</c> end to end (Spec 039 §12.2) over a developer's clone.</summary>
public sealed class CheckLocalTests : IDisposable
{
    private const string CartTests = "tests/CartTests.cs";
    private const string CartFqn = "Acme.Tests.CartTests.AddCounts";

    // Long before any test run: sessions that ended then are older than every edit a test makes.
    private static readonly DateTime LongAgo = new(2025, 6, 1, 9, 0, 0, DateTimeKind.Utc);

    private readonly List<IDisposable> _cleanup = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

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

    /// <summary>main: the block policy, the cart and its test; cloned, on <c>feature</c>.</summary>
    private LocalRepo Cart(string config = CheckCiTests.BlockPolicy) => Own(LocalRepo.WithMain(
        (".xping.yml", config), ("src/Cart.cs", CheckCiTests.Production), (CartTests, CheckCiTests.Tests)));

    /// <summary>A test class whose one test asserts twice, or once when weakened (XP001).</summary>
    private static string TestClass(string name, bool weakened)
    {
        StringBuilder text = new();
        text.Append("using Xunit;\n\nnamespace Acme.Tests;\n\npublic class ").Append(name).Append('\n');
        text.Append("{\n    [Fact]\n    public void AddCounts()\n    {\n        var cart = new Cart();\n        cart.Add();\n");
        if (!weakened)
            text.Append("        Assert.Equal(1, cart.Count);\n");
        text.Append("        Assert.True(cart.Count > 0);\n    }\n}\n");
        return text.ToString();
    }

    private static string[] Codes(CheckResult result) => CheckHarness.Codes(result);

    private static IEnumerable<string> FindingFiles(CheckResult result, string ruleId) =>
        result.Findings.Where(f => f.RuleId == ruleId).SelectMany(f => f.Locations).Select(l => l.Path).Distinct(StringComparer.Ordinal);

    // ---- Breakdown acceptance ----

    [Fact]
    public void UncommittedTestWeakeningIsAFinding()
    {
        LocalRepo repo = Cart();
        repo.Write(CartTests, CheckCiTests.WeakenedTests);

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        CheckResult result = run.Result;
        Assert.Equal(CheckMode.Local, result.Mode);
        Assert.Contains(result.Findings, f => f.RuleId == "XP001");
        Assert.True(result.Inputs.Head!.WorkingTree);
        Assert.Equal("feature", result.Inputs.Head.Ref);
        Assert.Equal(new BaseInput(repo.Origin.Head(), "origin/main", LocalRepo.FetchedAt), result.Inputs.Base);
        Assert.Null(result.Inputs.Provider);

        // LocalModeNeverTouchesTheNetwork.
        Assert.False(repo.Fetched);
        Assert.Equal(0, repo.Adapter.Calls);
    }

    [Fact]
    public void PushedAndUncommittedChangesAreBothChecked()
    {
        LocalRepo repo = Own(new LocalRepo());
        string fork = repo.Origin.Commit(
            "base",
            (".xping.yml", CheckCiTests.BlockPolicy),
            ("src/Cart.cs", CheckCiTests.Production),
            ("tests/OneTests.cs", TestClass("OneTests", weakened: false)),
            ("tests/TwoTests.cs", TestClass("TwoTests", weakened: false)),
            ("tests/ThreeTests.cs", TestClass("ThreeTests", weakened: false)));
        repo.Origin.Commit("others' work", ("README.md", "# Acme\n"));
        repo.CloneOrigin(startPoint: fork);

        // Two commits, pushed: the branch's upstream is at the second. Then an uncommitted edit.
        repo.Commit("one", ("tests/OneTests.cs", TestClass("OneTests", weakened: true)));
        string pushed = repo.Commit("two", ("tests/TwoTests.cs", TestClass("TwoTests", weakened: true)));
        repo.Clone.Run("update-ref", "refs/remotes/origin/feature", pushed);
        repo.Clone.Run("branch", "-q", "--set-upstream-to=origin/feature", "feature");
        repo.Write("tests/ThreeTests.cs", TestClass("ThreeTests", weakened: true));

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Assert.Equal(fork, run.Result.Inputs.Base!.Sha);
        Assert.Equal(
            ["tests/OneTests.cs", "tests/ThreeTests.cs", "tests/TwoTests.cs"],
            FindingFiles(run.Result, "XP001").Order(StringComparer.Ordinal));
        Assert.Equal(new ChangeCounts(3, 3), run.Result.Inputs.Changes);
    }

    [Fact]
    public async Task LocalSessionsAreNeverHistory()
    {
        LocalRepo repo = Own(new LocalRepo());
        Analyze.BatchFixtureTests.CommitTree(repo.Origin, Example("problem1-timeout", "base"), "base");
        repo.CloneOrigin();
        foreach (string file in Directory.EnumerateFiles(Example("problem1-timeout", "head"), "*", SearchOption.AllDirectories))
            repo.Write(Path.GetRelativePath(Example("problem1-timeout", "head"), file).Replace('\\', '/'), (await File.ReadAllTextAsync(file, Ct)).ReplaceLineEndings("\n"));

        const string key = "fqn:Acme.Orders.Tests.OrderServiceTests.OrderService_ProcessesBatch_Under250ms";
        HistoryBranch history = Own(HistoryBranch.Create());
        await history.AppendAsync(
            Enumerable.Range(0, 40).Select(i => history.NewRun("linux-x64/test", HistoryBranch.Pass(key, 180 + (i % 10 * 6)))), Ct);
        repo.FetchHistory(history);

        CheckRun historyOnly = repo.Check();

        // Fifteen local runs as slow as the loosened timeout allows.
        for (int i = 0; i < 15; i++)
        {
            DateTime started = LongAgo.AddHours(i);
            repo.AddSession(started, started.AddSeconds(5), new SessionTest(key[4..], DurationMs: 1900, Assembly: "Acme.Orders.Tests"));
        }

        CheckRun withSessions = repo.Check();

        ReportedFinding before = Assert.Single(historyOnly.Result.Findings, f => f.RuleId == "XP002");
        ReportedFinding after = Assert.Single(withSessions.Result.Findings, f => f.RuleId == "XP002");
        Assert.Equal(before.Level, after.Level);
        Assert.Equal(before.Message, after.Message);
        Assert.Equal(
            Assert.Single(before.Evidence, e => e.Kind == "durationBaseline"),
            Assert.Single(after.Evidence, e => e.Kind == "durationBaseline"));
        Assert.Equal(new HistoryInput(HistoryState.Available, CheckHarness.HistoryRef, 40), withSessions.Result.Inputs.History);
    }

    [Fact]
    public void NoHistoryBranchIsDiffOnlyWithANote()
    {
        LocalRepo repo = Cart();
        repo.Write(CartTests, CheckCiTests.WeakenedTests);

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Assert.Equal(new HistoryInput(HistoryState.Missing, CheckHarness.HistoryRef), run.Result.Inputs.History);
        Diagnostic note = Assert.Single(run.Result.Diagnostics, d => d.Code == DiagnosticCodes.LocalHistoryMissing);
        Assert.Equal(DiagnosticSeverity.Info, note.Severity);
        Assert.Equal(
            "No local copy of the history branch `origin/xping-history`; verdicts use the diff only. "
            + "To compare with CI history: `git fetch origin +refs/heads/xping-history:refs/remotes/origin/xping-history`.",
            note.Message);
        Assert.DoesNotContain(DiagnosticCodes.HistoryUnavailable, Codes(run.Result));
    }

    [Fact]
    public void ResultsOlderThanTheNewestEditWarn()
    {
        LocalRepo repo = Cart();
        repo.AddSession(LongAgo, LongAgo.AddSeconds(30), new SessionTest(CartFqn, File: CartTests));
        repo.Write(CartTests, CheckCiTests.WeakenedTests);

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Diagnostic stale = Assert.Single(run.Result.Diagnostics, d => d.Code == DiagnosticCodes.ResultsPredateChanges);
        Assert.Equal(DiagnosticSeverity.Warning, stale.Severity);
        Assert.Equal(
            "Results predate your changes: `tests/CartTests.cs` changed after the test run that covers it ended (2025-06-01T09:00:30Z). Re-run the tests, then check again.",
            stale.Message);
    }

    // ---- Changes ----

    [Fact]
    public void UntrackedTestFilesCountAndIgnoredFilesDont()
    {
        LocalRepo repo = Own(LocalRepo.WithMain(
            (".gitignore", "tests/Generated/\n"), ("src/Cart.cs", CheckCiTests.Production), (CartTests, CheckCiTests.Tests)));
        repo.Write("tests/NewTests.cs", TestClass("NewTests", weakened: false));
        repo.Write("tests/Generated/GeneratedTests.cs", TestClass("GeneratedTests", weakened: false));
        repo.Write("notes/todo.md", "- more tests\n");

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(new ChangeCounts(1, 1), run.Result.Inputs.Changes);
        Assert.True(run.Result.Inputs.Head!.WorkingTree);
    }

    [Fact]
    public void AStagedOnlyChangeCounts()
    {
        LocalRepo repo = Cart();
        repo.Write(CartTests, CheckCiTests.WeakenedTests);
        repo.Clone.Run("add", CartTests);

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Assert.Contains(run.Result.Findings, f => f.RuleId == "XP001");
        Assert.True(run.Result.Inputs.Head!.WorkingTree);
    }

    // ---- Exit 2 ----

    [Fact]
    public void NoOriginHeadExits2WithAHint()
    {
        LocalRepo repo = Cart();
        repo.Clone.Run("symbolic-ref", "--delete", "refs/remotes/origin/HEAD");

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Diagnostic noBase = Assert.Single(run.Result.Diagnostics, d => d.Code == DiagnosticCodes.DiffBaseNotFound);
        Assert.Contains("git remote set-head origin --auto", noBase.Message, StringComparison.Ordinal);
        Assert.Contains("--base", noBase.Message, StringComparison.Ordinal);
        Assert.Equal(CheckMode.Local, run.Result.Mode);
    }

    [Fact]
    public void AnExplicitBaseOverridesOriginHead()
    {
        LocalRepo repo = Own(new LocalRepo());
        string release = repo.Origin.Commit(
            "release", (".xping.yml", CheckCiTests.BlockPolicy), ("src/Cart.cs", CheckCiTests.Production), (CartTests, CheckCiTests.Tests));
        repo.Origin.Commit("later", ("README.md", "# Acme\n"));
        repo.CloneOrigin();
        repo.Clone.Run("branch", "release", release);
        repo.Write(CartTests, CheckCiTests.WeakenedTests);

        CheckRun run = repo.Check("--base", "release");

        // A local branch has no fetch time.
        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Assert.Equal(new BaseInput(release, "release"), run.Result.Inputs.Base);
        Assert.Equal(new ChangeCounts(2, 1), run.Result.Inputs.Changes);
    }

    [Fact]
    public void AShallowCloneWithoutTheMergeBaseExits2()
    {
        LocalRepo repo = Own(new LocalRepo());
        repo.Origin.Commit("base", ("src/Cart.cs", CheckCiTests.Production), (CartTests, CheckCiTests.Tests));
        repo.Origin.Run("checkout", "-q", "-b", "feature");
        repo.Origin.Commit("weaken", (CartTests, CheckCiTests.WeakenedTests));
        repo.Origin.Run("checkout", "-q", "main");
        repo.Origin.Commit("later", ("README.md", "# Acme\n"));
        repo.CloneOrigin(depth: 1, startPoint: "origin/feature");

        CheckRun run = repo.Check();

        // No deepening: nothing is fetched.
        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Contains(DiagnosticCodes.DiffBaseNotFound, Codes(run.Result));
        Assert.False(repo.Fetched);
    }

    [Fact]
    public void AnInvalidWorkingTreeConfigExits2()
    {
        LocalRepo repo = Cart();
        repo.Write(".xping.yml", CheckCiTests.InvalidConfig);

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Contains(DiagnosticCodes.ConfigInvalid, Codes(run.Result));
    }

    [Fact]
    public void AHistoryRefOnTheDefaultBranchExits2()
    {
        const string config = """
            schemaVersion: "1.0"
            history:
              ref: main
            """;
        LocalRepo repo = Cart(config);
        repo.Write(CartTests, CheckCiTests.WeakenedTests);

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Contains(DiagnosticCodes.HistoryRefRefused, Codes(run.Result));
    }

    [Fact]
    public void AnUnreadableResultsFileExits2()
    {
        LocalRepo repo = Cart();
        Directory.CreateDirectory(Path.Combine(repo.Root, "out"));
        File.Copy(RepositoryPaths.Combine("samples", "results", "junit", "invalid", "truncated.xml"), Path.Combine(repo.Root, "out", "truncated.xml"));

        CheckRun run = repo.Check("--results", "out/truncated.xml");

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Contains(DiagnosticCodes.InputUnreadable, Codes(run.Result));
    }

    // ---- Config, results, policy ----

    [Fact]
    public void TheWorkingTreeConfigIsTheHeadSide()
    {
        const string info = """
            schemaVersion: "1.0"
            policy:
              rules:
                XP001: info
            """;

        // Lowering in the working tree doesn't lower it: the base side still applies.
        LocalRepo lowered = Cart();
        lowered.Write(".xping.yml", info);
        lowered.Write(CartTests, CheckCiTests.WeakenedTests);
        Assert.Equal(ExitCodes.Blocked, lowered.Check().ExitCode);

        // Raising it does.
        LocalRepo raised = Cart(info);
        raised.Write(CartTests, CheckCiTests.WeakenedTests);
        Assert.Equal(ExitCodes.Success, raised.Check().ExitCode);
        raised.Write(".xping.yml", CheckCiTests.BlockPolicy);
        Assert.Equal(ExitCodes.Blocked, raised.Check().ExitCode);
    }

    [Fact]
    public void ConfigResultsAreNotReadLocally()
    {
        const string config = """
            schemaVersion: "1.0"
            results:
              - "out/*.xml"
            """;
        LocalRepo repo = Cart(config);
        Directory.CreateDirectory(Path.Combine(repo.Root, "out"));
        File.Copy(RepositoryPaths.Combine("samples", "results", "junit", "generic", "basic.xml"), Path.Combine(repo.Root, "out", "old.xml"));

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Empty(run.Result.Inputs.Results);
    }

    [Fact]
    public void OnlyTheLatestRunIsRead()
    {
        LocalRepo repo = Cart();
        repo.AddSession(LongAgo, LongAgo.AddSeconds(30), new SessionTest(CartFqn, "failed", CartTests));
        repo.AddSession(LongAgo.AddMinutes(10), LongAgo.AddMinutes(10).AddSeconds(30), new SessionTest(CartFqn, "passed", CartTests));

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(1, run.Result.Inputs.Results.Sum(file => file.Sessions ?? 0));
        Assert.DoesNotContain(run.Result.Findings, f => f.RuleId == "XP005");
    }

    [Fact]
    public void AgentAppliesTheOverlay()
    {
        const string config = """
            schemaVersion: "1.0"
            policy:
              rules:
                XP001: warn
              agents:
                default: block
            """;
        LocalRepo repo = Cart(config);
        repo.Write(CartTests, CheckCiTests.WeakenedTests);

        Assert.Equal(ExitCodes.Success, repo.Check().ExitCode);
        CheckRun run = repo.Check("--agent");

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        PolicySummary policy = run.Result.Policy!;
        Assert.Equal(AppliedPolicy.Agent, policy.Applied);
        Assert.Equal(Authorship.Agent, policy.Authorship);
        Assert.Equal("agentFlag", Assert.Single(policy.Signals).Kind);
    }

    // ---- Problem 3 ----

    [Fact]
    public async Task Problem3Locally()
    {
        // Spec 032 §13.2: two failing tests on a laptop, CI history from another environment, and
        // an uncommitted fix to the fee calculator saved before the run ended.
        const string tax = "Billing.Tests.TaxRoundingTests.Rounds_HalfEven";
        const string fee = "Billing.Tests.FeeCalculatorTests.Adds_Surcharge";
        const string taxFile = "tests/Billing.Tests/TaxRoundingTests.cs";
        const string feeCalculator = "src/Billing/FeeCalculator.cs";
        LocalRepo repo = Own(LocalRepo.WithMain(
            (taxFile, Problem3Test("TaxRoundingTests", "Rounds_HalfEven")),
            ("tests/Billing.Tests/FeeCalculatorTests.cs", Problem3Test("FeeCalculatorTests", "Adds_Surcharge")),
            (feeCalculator, "namespace Billing;\n\npublic sealed class FeeCalculator\n{\n    public decimal Surcharge => 1.5m;\n}\n")));
        repo.Write(feeCalculator, "namespace Billing;\n\npublic sealed class FeeCalculator\n{\n    public decimal Surcharge => 2.5m;\n}\n");
        File.SetLastWriteTimeUtc(Path.Combine(repo.Root, feeCalculator), LongAgo.AddHours(-1));
        repo.AddSession(
            LongAgo,
            LongAgo.AddSeconds(40),
            new SessionTest(tax, "failed", taxFile, Assembly: "Billing.Tests"),
            new SessionTest(fee, "failed", Assembly: "Billing.Tests"));

        // 377 runs on main in CI: the fee test never failed; the tax test ran 376 times, 23 flaky.
        HistoryBranch history = Own(HistoryBranch.Create());
        await history.AppendAsync(
            Enumerable.Range(1, 377).Select(i =>
            {
                List<RunTest> tests = [HistoryBranch.Pass("fqn:" + fee, 20)];
                if (i > 1)
                    tests.Add(i % 16 == 0 ? HistoryBranch.Flaky("fqn:" + tax, 40) : HistoryBranch.Pass("fqn:" + tax, 40));
                return history.NewRun("linux-x64-ubuntu-24.04", [.. tests]);
            }),
            Ct);
        repo.FetchHistory(history);

        CheckRun run = repo.Check();

        // problem3-triage.json's shape (Spec 007): local, pass, two XP005 info verdicts, the base's
        // age, uncommitted changes, and no XPD054.
        Assert.Equal(ExitCodes.Success, run.ExitCode);
        CheckResult result = run.Result;
        Assert.Equal(CheckMode.Local, result.Mode);
        Assert.Equal(CheckOutcome.Pass, result.Outcome);
        Assert.Equal(LocalRepo.FetchedAt, result.Inputs.Base!.FetchedAt);
        Assert.True(result.Inputs.Head!.WorkingTree);
        Assert.Equal(new ChangeCounts(1, 0), result.Inputs.Changes);
        Assert.Equal(new HistoryInput(HistoryState.Available, CheckHarness.HistoryRef, 377), result.Inputs.History);
        Assert.DoesNotContain(DiagnosticCodes.ResultsPredateChanges, Codes(result));

        ReportedFinding[] triage = [.. result.Findings.Where(f => f.RuleId == "XP005")];
        Assert.Equal(2, triage.Length);
        Assert.All(triage, f => Assert.Equal(PolicyLevel.Info, f.Level));
        Assert.All(triage, f => Assert.EndsWith("(history from another environment).", f.Message, StringComparison.Ordinal));
        Assert.Equal(("rerun", "flakyOnMain"), Verdict(Assert.Single(triage, f => Key(f) == "fqn:" + tax)));
        ReportedFinding feeFinding = Assert.Single(triage, f => Key(f) == "fqn:" + fee);
        Assert.Equal(("investigate", "neverFailsOnMain"), Verdict(feeFinding));
        Assert.Contains(feeFinding.Evidence, e => e.Kind == "changeLink");

        static string? Key(ReportedFinding finding) => (finding.Subject as ReportedTestSubject)?.Key;

        static (string Verdict, string Reason) Verdict(ReportedFinding finding)
        {
            var verdict = Assert.Single(finding.Evidence, e => e.Kind == "triageVerdict");
            return (verdict.Data["verdict"].ToString()!, verdict.Data["reason"].ToString()!);
        }
    }

    private static string Problem3Test(string type, string method) =>
        $"using Xunit;\n\nnamespace Billing.Tests;\n\npublic class {type}\n{{\n    [Fact]\n    public void {method}() => Assert.True(true);\n}}\n";

    // ---- What local mode never does ----

    [Fact]
    public async Task ABlobMissingFromAPartialCloneIsXPD042()
    {
        Assert.SkipUnless(GitAtLeast(2, 44), "GIT_NO_LAZY_FETCH needs git 2.44.");
        LocalRepo repo = Cart();
        HistoryBranch history = Own(HistoryBranch.Create());
        await history.AppendAsync(
            Enumerable.Range(0, 12).Select(i => history.NewRun("linux-x64/test", HistoryBranch.Pass("fqn:" + CartFqn, 100 + i))), Ct);

        // The history branch reaches the clone blobless, as a partial clone fetches it.
        repo.Origin.Run("config", "uploadpack.allowFilter", "true");
        repo.Origin.Run("fetch", "-q", "--no-write-fetch-head", history.Url.AbsoluteUri, $"+refs/heads/{CheckHarness.HistoryRef}:refs/heads/{CheckHarness.HistoryRef}");
        repo.Clone.Run("config", "core.repositoryformatversion", "1");
        repo.Clone.Run("config", "remote.origin.promisor", "true");
        repo.Clone.Run("config", "remote.origin.partialclonefilter", "blob:none");
        repo.Clone.Run("config", "extensions.partialClone", "origin");
        repo.Clone.Run(
            "fetch", "-q", "--filter=blob:none", "--no-write-fetch-head", "origin",
            $"+refs/heads/{CheckHarness.HistoryRef}:refs/remotes/origin/{CheckHarness.HistoryRef}");
        repo.Write(CartTests, CheckCiTests.WeakenedTests);

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Assert.Equal(HistoryState.Unreadable, run.Result.Inputs.History!.State);
        Assert.Contains(DiagnosticCodes.HistoryUnavailable, Codes(run.Result));
        Assert.False(repo.Fetched);
    }

    [Fact]
    public void ADirtySubmoduleIsNotAnUncommittedChange()
    {
        using TempGitRepo library = TempGitRepo.Init();
        library.Commit("lib", ("lib.txt", "lib\n"));
        LocalRepo repo = Own(new LocalRepo());
        repo.Origin.Commit("base", ("src/Cart.cs", CheckCiTests.Production), (CartTests, CheckCiTests.Tests));
        repo.Origin.Run("submodule", "add", "-q", library.Url, "libs/lib");
        repo.Origin.Commit("submodule");
        repo.CloneOrigin();
        repo.Clone.Run("submodule", "update", "-q", "--init");
        File.WriteAllText(Path.Combine(repo.Root, "libs", "lib", "lib.txt"), "changed\n");
        File.WriteAllText(Path.Combine(repo.Root, "libs", "lib", "new.txt"), "new\n");

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.False(run.Result.Inputs.Head!.WorkingTree);
        Assert.Equal(new ChangeCounts(0, 0), run.Result.Inputs.Changes);
    }

    [Fact]
    public void CheckLocalInACiJobReadsNoProvider()
    {
        LocalRepo repo = Cart();
        repo.Write(CartTests, CheckCiTests.WeakenedTests);
        FakeEnvironment github = new(
            ("GITHUB_ACTIONS", "true"),
            ("GITHUB_EVENT_NAME", "pull_request"),
            ("GITHUB_REPOSITORY", "acme/shop"),
            ("GITHUB_SHA", repo.Clone.Head()),
            ("GITHUB_RUN_ID", "4242"),
            ("GITHUB_TOKEN", CheckHarness.Token));

        CheckRun run = repo.Check(github);

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Assert.Equal(CheckMode.Local, run.Result.Mode);
        Assert.Null(run.Result.Inputs.Provider);
        Assert.Null(run.Result.Inputs.Run);
        Assert.Equal(0, repo.Adapter.Calls);
        Assert.DoesNotContain(CheckStages.Provider, run.Result.Timing!.Stages.Select(stage => stage.Name));
    }

    [Fact]
    public void NothingIsWritten()
    {
        LocalRepo repo = Cart();
        repo.Write(CartTests, CheckCiTests.WeakenedTests);
        repo.AddSession(LongAgo, LongAgo.AddSeconds(30), new SessionTest(CartFqn, File: CartTests));

        // Stat-dirty: the index's stat data no longer matches, the content does.
        File.SetLastWriteTimeUtc(Path.Combine(repo.Root, "src", "Cart.cs"), DateTime.UtcNow.AddDays(-1));
        Dictionary<string, byte[]> before = Snapshot(repo.Root);

        CheckRun run = repo.Check();

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Assert.Equal(new ChangeCounts(1, 1), run.Result.Inputs.Changes);
        Dictionary<string, byte[]> after = Snapshot(repo.Root);
        Assert.Equal(before.Keys.Order(StringComparer.Ordinal), after.Keys.Order(StringComparer.Ordinal));
        Assert.All(before, entry => Assert.True(entry.Value.AsSpan().SequenceEqual(after[entry.Key]), entry.Key + " changed"));
    }

    private static readonly string[] GitFiles = ["index", "packed-refs", "config", "HEAD", "FETCH_HEAD"];

    // The repo's refs, index, logs and config, and the store.
    private static Dictionary<string, byte[]> Snapshot(string root)
    {
        string git = Path.Combine(root, ".git");
        string[] directories = [Path.Combine(git, "refs"), Path.Combine(git, "logs"), Path.Combine(root, ".xping")];
        IEnumerable<string> files = directories
            .Where(Directory.Exists)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            .Concat(GitFiles.Select(name => Path.Combine(git, name)).Where(File.Exists));
        return files.ToDictionary(path => Path.GetRelativePath(root, path), File.ReadAllBytes, StringComparer.Ordinal);
    }

    [Fact]
    public void TheSameInputsGiveTheSameBytes()
    {
        LocalRepo repo = Cart();
        repo.Write(CartTests, CheckCiTests.WeakenedTests);
        repo.AddSession(LongAgo, LongAgo.AddSeconds(30), new SessionTest(CartFqn, File: CartTests));

        CheckRun first = repo.Check();
        CheckRun second = repo.Check();

        Assert.Equal(CheckHarness.Comparable(first.Output), CheckHarness.Comparable(second.Output));
        Assert.Contains("\"fetchedAt\": \"2026-01-01T00:00:00Z\"", first.Output, StringComparison.Ordinal);
    }

    private static string Example(string name, string side) => RepositoryPaths.Combine("samples", "check", name, side);

    private static bool GitAtLeast(int major, int minor)
    {
        string text = new Xping.Core.Git.GitRunner().Run(Path.GetTempPath(), ["version"], CancellationToken.None).FirstLine;
        string[] parts = text.Replace("git version ", string.Empty, StringComparison.Ordinal).Split(' ')[0].Split('.');
        Version installed = new(
            int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture),
            int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
        return installed >= new Version(major, minor);
    }
}
