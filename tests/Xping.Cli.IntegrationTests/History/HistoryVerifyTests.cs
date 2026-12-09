// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xping.Cli.History;
using Xping.Cli.Hosting;
using Xping.Cli.IntegrationTests.Check;
using Xping.Cli.IntegrationTests.Record;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Runs;
using Xping.History;
using Xping.History.Git;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.Providers;
using Xping.Providers.Comments;
using Xping.Testing;
using Xping.Testing.Cli;
using Xping.Testing.Providers;
using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.IntegrationTests.History;

/// <summary><c>xping history verify</c> end to end (Spec 084 §13.3), over a history branch in a local bare repository.</summary>
public sealed class HistoryVerifyTests : IDisposable
{
    private const string Ref = CheckHarness.HistoryRef;

    private readonly TempGitRepo _repo;
    private readonly HistoryBranch _history;
    private readonly string _head;

    public HistoryVerifyTests()
    {
        _repo = TempGitRepo.Init();
        _head = _repo.Commit("init", ("README.md", "# shop\n"));
        _history = HistoryBranch.Create();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // After HistoryBranch's compaction, which it dates a year after its first run.
    private static FakeTimeProvider Clock => new(HistoryBranch.Day0.AddDays(366));

    public void Dispose()
    {
        _repo.Dispose();
        _history.Dispose();
    }

    [Fact]
    public async Task AnUntouchedHistoryExits0()
    {
        await WriteHistoryAsync();

        VerifyRun run = await VerifyAsync(RecordHarness.Push(_head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Empty(run.Diagnostics);
        Assert.Matches(@"^Verified `xping-history` up to [0-9a-f]{7}: 4 commits, 1 compaction replayed, \d+ files checked\. Passed\.$", run.Lines[^1]);
    }

    [Fact]
    public async Task AnEditedRunFileExits4WithXPD073AndXPD061()
    {
        await WriteHistoryAsync();
        string run0 = _history.Paths().First(p => p.StartsWith(HistoryPaths.Runs, StringComparison.Ordinal));
        string good = Tip();
        string edit = PushEdits((run0, Slower(run0)));

        VerifyRun run = await VerifyAsync(RecordHarness.Push(_head));

        Assert.Equal(ExitCodes.HistoryVerificationFailed, run.ExitCode);
        Assert.Equal([DiagnosticCodes.HistoryMismatch, DiagnosticCodes.HistoryNotVerified], run.Codes);
        Assert.Equal($"Commit {edit[..7]} changed {run0}; run and change files are never edited.", run.Diagnostics[0].Message);
        Assert.Equal(
            $"History on `{Ref}` failed verification; last good commit {good[..7]} (see docs/reference/history.md#repairing-history).",
            run.Diagnostics[1].Message);
        Assert.EndsWith("Failed: 1 mismatch in 1 commit.", run.Lines[^1], StringComparison.Ordinal);
        Assert.Contains(run.Diagnostics[0].Message, run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoHistoryIsNothingToVerify()
    {
        VerifyRun run = await VerifyAsync(RecordHarness.Push(_head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Empty(run.Diagnostics);
        Assert.Equal([$"No history on `{Ref}` yet; nothing to verify."], run.Lines);
    }

    [Fact]
    public async Task OutsideCIIsXPD061AndExit2()
    {
        await WriteHistoryAsync();
        TestHistoryFactory factory = Factory();

        VerifyRun run = await VerifyAsync(context: null, factory: factory);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Diagnostic diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(DiagnosticCodes.HistoryNotVerified, diagnostic.Code);
        Assert.Equal("History can't be verified outside CI: no CI provider detected.", diagnostic.Message);
        Assert.Equal(0, factory.Opens);
        Assert.Empty(run.Output);
    }

    [Fact]
    public async Task AnUnexpectedFailureIsAnInternalError()
    {
        TestHistoryFactory factory = new(() => throw new InvalidOperationException("the store broke"));

        VerifyRun run = await VerifyAsync(RecordHarness.Push(_head), factory: factory);

        Assert.Equal(ExitCodes.InternalError, run.ExitCode);
        Diagnostic diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(DiagnosticCodes.InternalError, diagnostic.Code);
        Assert.Equal("System.InvalidOperationException: the store broke", diagnostic.Message);
        Assert.Empty(run.Output);
    }

    [Fact]
    public async Task AFailedFullFetchIsExit2()
    {
        Uri missing = new(Path.Combine(Path.GetTempPath(), "xping-missing-" + Guid.NewGuid().ToString("N")[..12], "history.git"));
        TestHistoryFactory factory = new(() => GitHistoryStore.Remote(
            new GitRunner(),
            new GitHistoryStoreOptions(
                new GitHistoryRemote(missing, null, null, []),
                Ref,
                false,
                new HistoryProducer("xping", "0.0.0"),
                TimeProvider.System,
                (_, _) => Task.CompletedTask,
                () => 0.5)));

        VerifyRun run = await VerifyAsync(RecordHarness.Push(_head), factory: factory);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Diagnostic diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(DiagnosticCodes.HistoryNotVerified, diagnostic.Code);
        Assert.StartsWith($"History on `{Ref}` couldn't be verified: Fetching all of {Ref}", diagnostic.Message, StringComparison.Ordinal);
        Assert.Empty(run.Output);
    }

    [Fact]
    public async Task ANewerHistorySaysUpgrade()
    {
        _history.Seed(("meta.json", """{"schemaVersion":"2.0","kind":"meta","createdAt":"2026-11-28T09:00:00.000Z","producer":{"name":"xping","version":"9.0.0"}}"""));

        VerifyRun run = await VerifyAsync(RecordHarness.Push(_head));

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal([DiagnosticCodes.HistoryVersionUnsupported, DiagnosticCodes.HistoryNotVerified], run.Codes);
        Assert.Equal($"History on `{Ref}` was written by a newer Xping; upgrade to verify.", run.Diagnostics[1].Message);
    }

    [Fact]
    public async Task APullRequestMayVerify()
    {
        await WriteHistoryAsync();
        ProviderContext pullRequest = RecordHarness.Push(_head) with
        {
            Event = RunEvent.PullRequest,
            Branch = "feature/cart",
            Tokens = new TokenPresence(Api: true, HistoryWriter: false),
        };

        VerifyRun run = await VerifyAsync(pullRequest, secrets: new ProviderSecrets(new VcsCredential(RecordHarness.JobToken), null, new VcsCredential(RecordHarness.JobToken), []));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.EndsWith("Passed.", run.Lines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task VerboseListsEveryMismatch()
    {
        await _history.AppendAsync(
            Enumerable.Range(0, 12).Select(i => _history.NewRun("linux-x64/test", HistoryBranch.Pass("fqn:Shop.Tests.T" + i, 10))), Ct);
        string[] runs = [.. _history.Paths().Where(p => p.StartsWith(HistoryPaths.Runs, StringComparison.Ordinal))];
        PushEdits([.. runs.Select(path => (path, Slower(path)))]);

        VerifyRun capped = await VerifyAsync(RecordHarness.Push(_head));
        VerifyRun all = await VerifyAsync(RecordHarness.Push(_head), verbose: true);

        Assert.Equal(11, capped.Diagnostics.Count(d => d.Code == DiagnosticCodes.HistoryMismatch));
        Assert.Equal("… and 2 more mismatches.", capped.Diagnostics[^2].Message);
        Assert.Equal(12, all.Diagnostics.Count(d => d.Code == DiagnosticCodes.HistoryMismatch));
        Assert.EndsWith("Failed: 12 mismatches in 1 commit.", all.Lines[^1], StringComparison.Ordinal);
    }

    private TestHistoryFactory Factory() => new(() => _history.Store());

    private async Task WriteHistoryAsync()
    {
        await _history.AppendAsync([_history.NewRun("linux-x64/test", HistoryBranch.Pass("fqn:Shop.Tests.A", 10))], Ct);
        await _history.AppendAsync([_history.NewRun("linux-x64/test", HistoryBranch.Flaky("fqn:Shop.Tests.A", 12))], Ct);
        await _history.CompactAsync(Ct);
        await _history.AppendAsync([_history.NewRun("linux-x64/test", HistoryBranch.Pass("fqn:Shop.Tests.B", 3))], Ct);
    }

    private string Tip() => new GitRunner().Run(_history.Root, ["rev-parse", "refs/heads/" + Ref], CancellationToken.None).FirstLine;

    // The run file with every test 1 s slower: still valid, so only the edit is wrong.
    private string Slower(string path)
    {
        RunFile run = HistoryJson.ReadRun(Encoding.UTF8.GetBytes(_history.Show(path)), path).Value!;
        RunFile edited = run with { Tests = [.. run.Tests.Select(test => test with { DurationMs = test.DurationMs + 1000 })] };
        return Encoding.UTF8.GetString(HistoryJson.Write(edited));
    }

    private string PushEdits(params (string Path, string Text)[] files) => _history.PushEdits(files);

    private async Task<VerifyRun> VerifyAsync(
        ProviderContext? context, TestHistoryFactory? factory = null, ProviderSecrets? secrets = null, bool verbose = false)
    {
        var adapter = new FakeProviderAdapter(context?.Provider ?? SessionCiProvider.GitHub)
        {
            Active = context is not null,
            Context = context ?? new ProviderContext { Provider = SessionCiProvider.GitHub, Event = RunEvent.Push },
            Secrets = secrets ?? RecordHarness.Secrets,
            Api = NoProviderApi.Instance,
        };
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var providers = new ProviderContextSource(new FakeEnvironment(), [adapter], NullLogger<ProviderContextSource>.Instance);
        var cli = new CliContext(output, error, new StubWorkspace(_repo.Root), new FakeReporter(), Clock, providers)
        {
            History = factory ?? Factory(),
            Log = new RecordingLogger(),
        };

        HistoryVerifyPipeline pipeline = HistoryVerifyPipeline.Create(cli);
        int exitCode = await pipeline.RunAsync(new HistoryVerifyOptions(null, ProviderChoice.Auto, verbose), Ct);
        return new VerifyRun(exitCode, output.ToString(), error.ToString(), pipeline.Diagnostics);
    }

    private sealed record VerifyRun(int ExitCode, string Output, string Error, IReadOnlyList<Diagnostic> Diagnostics)
    {
        public string[] Lines => Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        public string[] Codes => [.. Diagnostics.Select(d => d.Code)];
    }
}
