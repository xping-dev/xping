// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xping.Cli.Compact;
using Xping.Cli.History;
using Xping.Cli.Hosting;
using Xping.Cli.IntegrationTests.Check;
using Xping.Cli.IntegrationTests.Compact;
using Xping.Cli.IntegrationTests.Record;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Runs;
using Xping.History;
using Xping.History.Git;
using Xping.History.Model;
using Xping.History.Projection;
using Xping.History.Serialization;
using Xping.Providers;
using Xping.Testing;
using Xping.Testing.Cli;
using Xping.Testing.Providers;

namespace Xping.Cli.IntegrationTests.History;

/// <summary><c>xping history repair</c> end to end (Spec 084 §13.3), over a history branch in a local bare repository.</summary>
public sealed class HistoryRepairTests : IDisposable
{
    private const string Ref = CheckHarness.HistoryRef;

    private readonly TempGitRepo _repo;
    private readonly HistoryBranch _history;
    private readonly string _head;

    public HistoryRepairTests()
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
    public async Task RepairRollsBackAndTheNextCompactPasses()
    {
        await WriteHistoryAsync();
        string run0 = FirstRun();
        string good = Tip();
        string edit = PushEdits((run0, Slower(run0)));

        Run run = await RepairAsync(RecordHarness.Push(_head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Empty(run.Diagnostics);
        Assert.Equal([$"Rolled back `{Ref}` to {good[..7]}: undid 1 commit."], run.Lines);
        Assert.Equal(edit, Git("rev-parse", Tip() + "^"));
        Assert.Equal(Git("rev-parse", good + "^{tree}"), Git("rev-parse", Tip() + "^{tree}"));
        Assert.Equal($"xping history repair: roll back to {good[..7]} [skip ci]", Git("log", "-1", "--format=%s", Tip()));

        // The next compact verifies the restored history and folds it, and the whole of it verifies.
        CompactRun compact = await CompactHarness.RunAsync(
            _repo.Root,
            CompactHarness.Scheduled(_head),
            CompactHarness.Options(retainDays: 3650),
            Factory(),
            new FullFetchHistoryVerifier(new GitRunner()),
            HistoryBranch.Day0.AddDays(365).AddHours(1),
            Ct);
        Assert.Equal(ExitCodes.Success, compact.ExitCode);
        Assert.Empty(compact.Diagnostics);
        Assert.Equal(["Folded 1 run into 1 stats shard."], compact.Lines);

        Run verify = await VerifyAsync(RecordHarness.Push(_head));

        Assert.Equal(ExitCodes.Success, verify.ExitCode);
        Assert.Equal($"Commit {edit[..7]} was rolled back to {good[..7]} by {Git("rev-parse", Tip() + "^")[..7]}.", verify.Lines[0]);
        Assert.Matches(@"2 compactions replayed, \d+ files checked\. Passed\.$", verify.Lines[^1]);
    }

    [Fact]
    public async Task ADeletedMetaIsRepaired()
    {
        await WriteHistoryAsync();
        string good = Tip();
        PushCommit(work =>
        {
            work.Run("rm", "-q", HistoryPaths.Meta);
            work.Commit("delete meta.json");
        });

        Run run = await RepairAsync(RecordHarness.Push(_head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal([$"Rolled back `{Ref}` to {good[..7]}: undid 1 commit."], run.Lines);
        Assert.Contains(HistoryPaths.Meta, _history.Paths());
        Assert.Equal(ExitCodes.Success, (await VerifyAsync(RecordHarness.Push(_head))).ExitCode);
    }

    [Fact]
    public async Task NoRollbackToACommitWithoutMeta()
    {
        _history.Seed(("README.md", "history notes\n"));
        string notes = Tip();
        RunFile file = _history.NewRun("linux-x64/test", HistoryBranch.Pass("fqn:Shop.Tests.A", 10));
        PushEdits((RunFileNames.Path(file), Encoding.UTF8.GetString(HistoryJson.Write(file))));
        string tip = Tip();

        Run run = await RepairAsync(RecordHarness.Push(_head));

        Assert.Equal(ExitCodes.HistoryVerificationFailed, run.ExitCode);
        Diagnostic diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(DiagnosticCodes.HistoryNotRepaired, diagnostic.Code);
        Assert.Equal(
            $"History on `{Ref}` can't be rolled back: the last good commit {notes[..7]} has no meta.json; reset it (see docs/reference/history.md#repairing-history).",
            diagnostic.Message);
        Assert.Equal(tip, Tip());
    }

    [Fact]
    public async Task AnUnrepairableHistoryIsExit4WithXPD074()
    {
        RunFile file = _history.NewRun("linux-x64/test", HistoryBranch.Pass("fqn:Shop.Tests.A", 10));
        _history.Seed((RunFileNames.Path(file), Encoding.UTF8.GetString(HistoryJson.Write(file))));
        string tip = Tip();

        Run run = await RepairAsync(RecordHarness.Push(_head));

        Assert.Equal(ExitCodes.HistoryVerificationFailed, run.ExitCode);
        Assert.Equal([DiagnosticCodes.HistoryNotRepaired], run.Codes);
        Assert.Contains("can't be rolled back: its first commit is already bad, so no commit is good; reset it", run.Diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Equal(tip, Tip());
        Assert.Empty(run.Output);
    }

    [Fact]
    public async Task ADryRunPushesNothing()
    {
        await WriteHistoryAsync();
        string run0 = FirstRun();
        string good = Tip();
        string edit = PushEdits((run0, Slower(run0)));

        Run run = await RepairAsync(RecordHarness.Push(_head), dryRun: true, verbose: true);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(
            [$"Would roll back `{Ref}` to {good[..7]}: undid 1 commit.", "Would restore " + run0, "Dry run: nothing written."],
            run.Lines);
        Assert.Equal(edit, Tip());
    }

    [Fact]
    public async Task NothingToRepairIsExit0()
    {
        Run none = await RepairAsync(RecordHarness.Push(_head));
        await WriteHistoryAsync();
        string tip = Tip();

        Run clean = await RepairAsync(RecordHarness.Push(_head));

        Assert.Equal((ExitCodes.Success, ExitCodes.Success), (none.ExitCode, clean.ExitCode));
        Assert.Equal([$"No history on `{Ref}` yet; nothing to repair."], none.Lines);
        Assert.Equal([$"History on `{Ref}` verifies; nothing to repair."], clean.Lines);
        Assert.Empty(clean.Diagnostics);
        Assert.Equal(tip, Tip());
    }

    [Fact]
    public async Task ARecordDuringRepairIsKept()
    {
        await WriteHistoryAsync();
        string run0 = FirstRun();
        string good = Tip();
        PushEdits((run0, Slower(run0)));
        RunFile recorded = _history.NewRun("linux-x64/test", HistoryBranch.Pass("fqn:Shop.Tests.C", 4));
        string recordedPath = RunFileNames.Path(recorded);

        // The store dates the rollback commit just before its first push: record lands then.
        var clock = new BeforeFirstCommit(() =>
            PushEdits((recordedPath, Encoding.UTF8.GetString(HistoryJson.Write(recorded)))));
        Run run = await RepairAsync(RecordHarness.Push(_head), factory: new TestHistoryFactory(() => _history.Store(writable: true, clock)));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal([$"Rolled back `{Ref}` to {good[..7]}: undid 2 commits, kept 1 run file added since."], run.Lines);
        Assert.Contains(recordedPath, _history.Paths());
        Assert.Equal(ExitCodes.Success, (await VerifyAsync(RecordHarness.Push(_head))).ExitCode);
    }

    [Fact]
    public async Task APullRequestRefusesRepair()
    {
        await WriteHistoryAsync();
        PushEdits((FirstRun(), "{}"));
        string tip = Tip();
        TestHistoryFactory factory = Factory();
        ProviderContext pullRequest = RecordHarness.Push(_head) with
        {
            Event = RunEvent.PullRequest,
            Branch = "feature/cart",
            Tokens = new TokenPresence(Api: true, HistoryWriter: false),
        };

        Run run = await RepairAsync(pullRequest, factory: factory);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Diagnostic diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(DiagnosticCodes.HistoryWriteRefused, diagnostic.Code);
        Assert.Equal("History is written only from default-branch runs; this is a pullRequest run.", diagnostic.Message);
        Assert.Equal(0, factory.Opens);
        Assert.Equal(tip, Tip());
    }

    [Fact]
    public async Task ProviderNoneRefusesRepair()
    {
        await WriteHistoryAsync();
        string tip = Tip();
        TestHistoryFactory factory = Factory();

        Run run = await RepairAsync(RecordHarness.Push(_head), factory: factory, provider: ProviderChoice.None);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Diagnostic diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(DiagnosticCodes.HistoryWriteRefused, diagnostic.Code);
        Assert.Equal("history repair runs only in CI: --provider none turns CI off.", diagnostic.Message);
        Assert.Equal(0, factory.Opens);
        Assert.Equal(tip, Tip());
    }

    [Fact]
    public async Task ANewerHistorySaysUpgradeToRepair()
    {
        _history.Seed(("meta.json", """{"schemaVersion":"2.0","kind":"meta","createdAt":"2026-11-28T09:00:00.000Z","producer":{"name":"xping","version":"9.0.0"}}"""));
        string tip = Tip();

        Run run = await RepairAsync(RecordHarness.Push(_head));

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(
            [DiagnosticCodes.HistoryVersionUnsupported, DiagnosticCodes.HistoryNotVerified],
            run.Diagnostics.Select(d => d.Code));
        Assert.Equal($"History on `{Ref}` was written by a newer Xping; upgrade to repair.", run.Diagnostics[1].Message);
        Assert.Equal(tip, Tip());
    }

    [Fact]
    public async Task AnUnexpectedFailureIsAnInternalError()
    {
        await WriteHistoryAsync();
        string tip = Tip();
        TestHistoryFactory factory = new(() => throw new InvalidOperationException("the store broke"));

        Run run = await RepairAsync(RecordHarness.Push(_head), factory: factory);

        Assert.Equal(ExitCodes.InternalError, run.ExitCode);
        Diagnostic diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(DiagnosticCodes.InternalError, diagnostic.Code);
        Assert.Equal("System.InvalidOperationException: the store broke", diagnostic.Message);
        Assert.Equal(tip, Tip());
    }

    [Fact]
    public async Task ARejectedTokenIsXPD056AndExit2()
    {
        await using RejectingServer server = new();
        TestHistoryFactory factory = new(() => GitHistoryStore.Remote(
            new GitRunner(),
            new GitHistoryStoreOptions(
                new GitHistoryRemote(server.Url, null, GitCredential.Bearer(RecordHarness.WriterToken), []),
                Ref,
                true,
                new HistoryProducer("xping", "0.0.0"),
                TimeProvider.System,
                (_, _) => Task.CompletedTask,
                () => 0.5)));

        Run run = await RepairAsync(RecordHarness.Push(_head), factory: factory);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Diagnostic diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(DiagnosticCodes.HistoryWriteRefused, diagnostic.Code);
        Assert.StartsWith("The writer credential was rejected: ", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(RecordHarness.WriterToken, run.Error, StringComparison.Ordinal);
        Assert.Empty(run.Output);
    }

    private TestHistoryFactory Factory() => new(() => _history.Store(writable: true));

    private async Task WriteHistoryAsync()
    {
        await _history.AppendAsync([_history.NewRun("linux-x64/test", HistoryBranch.Pass("fqn:Shop.Tests.A", 10))], Ct);
        await _history.AppendAsync([_history.NewRun("linux-x64/test", HistoryBranch.Flaky("fqn:Shop.Tests.A", 12))], Ct);
        await _history.CompactAsync(Ct);
        await _history.AppendAsync([_history.NewRun("linux-x64/test", HistoryBranch.Pass("fqn:Shop.Tests.B", 3))], Ct);
    }

    private string FirstRun() => _history.Paths().First(p => p.StartsWith(HistoryPaths.Runs, StringComparison.Ordinal));

    private string Tip() => Git("rev-parse", "refs/heads/" + Ref);

    private string Git(params string[] args) => new GitRunner().Run(_history.Root, args, CancellationToken.None).FirstLine;

    // The run file with every test 1 s slower: still valid, so only the edit is wrong.
    private string Slower(string path)
    {
        RunFile run = HistoryJson.ReadRun(Encoding.UTF8.GetBytes(_history.Show(path)), path).Value!;
        RunFile edited = run with { Tests = [.. run.Tests.Select(test => test with { DurationMs = test.DurationMs + 1000 })] };
        return Encoding.UTF8.GetString(HistoryJson.Write(edited));
    }

    private string PushEdits(params (string Path, string Text)[] files) => _history.PushEdits(files);

    private string PushCommit(Action<TempGitRepo> change) => _history.PushCommit(change);

    private Task<Run> RepairAsync(
        ProviderContext context,
        TestHistoryFactory? factory = null,
        bool dryRun = false,
        bool verbose = false,
        ProviderChoice provider = ProviderChoice.Auto) =>
        RunAsync(context, factory, cli =>
        {
            HistoryRepairPipeline pipeline = HistoryRepairPipeline.Create(cli);
            return (pipeline.RunAsync(new HistoryRepairOptions(null, provider, dryRun, verbose), Ct), () => pipeline.Diagnostics);
        });

    private Task<Run> VerifyAsync(ProviderContext context) =>
        RunAsync(context, null, cli =>
        {
            HistoryVerifyPipeline pipeline = HistoryVerifyPipeline.Create(cli);
            return (pipeline.RunAsync(new HistoryVerifyOptions(null, ProviderChoice.Auto, false), Ct), () => pipeline.Diagnostics);
        });

    private async Task<Run> RunAsync(
        ProviderContext context,
        TestHistoryFactory? factory,
        Func<CliContext, (Task<int> Run, Func<IReadOnlyList<Diagnostic>> Diagnostics)> start)
    {
        var adapter = new FakeProviderAdapter(context.Provider)
        {
            Active = true,
            Context = context,
            Secrets = RecordHarness.Secrets,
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

        (Task<int> running, Func<IReadOnlyList<Diagnostic>> diagnostics) = start(cli);
        int exitCode = await running;
        return new Run(exitCode, output.ToString(), error.ToString(), diagnostics());
    }

    private sealed record Run(int ExitCode, string Output, string Error, IReadOnlyList<Diagnostic> Diagnostics)
    {
        public string[] Lines => Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        public string[] Codes => [.. Diagnostics.Select(d => d.Code)];
    }

    /// <summary>The system clock, running an action the first time it is read.</summary>
    private sealed class BeforeFirstCommit(Action action) : TimeProvider
    {
        private bool _done;

        public override DateTimeOffset GetUtcNow()
        {
            if (!_done)
            {
                _done = true;
                action();
            }

            return base.GetUtcNow();
        }
    }

    /// <summary>An HTTP server on 127.0.0.1 that answers every request with 401, as a server does to a rejected token.</summary>
    private sealed class RejectingServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;

        public RejectingServer()
        {
            _listener.Start();
            int port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            Url = new Uri(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}/history.git"));
            _loop = Task.Run(AcceptAsync);
        }

        public Uri Url { get; }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            _listener.Dispose();
            try
            {
                await _loop;
            }
            catch (OperationCanceledException)
            {
                // Stopped.
            }

            _stop.Dispose();
        }

        private async Task AcceptAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_stop.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
                {
                    return;
                }

                _ = Task.Run(() => RejectAsync(client));
            }
        }

        private static async Task RejectAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    NetworkStream stream = client.GetStream();
                    byte[] one = new byte[1];
                    var head = new List<byte>();
                    while (head.Count < 4 || !(head[^4] == '\r' && head[^3] == '\n' && head[^2] == '\r' && head[^1] == '\n'))
                    {
                        if (await stream.ReadAsync(one) == 0)
                            return;
                        head.Add(one[0]);
                    }

                    await stream.WriteAsync(
                        "HTTP/1.1 401 Unauthorized\r\nWWW-Authenticate: Basic realm=\"test\"\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
                }
                catch (Exception ex) when (ex is IOException or SocketException)
                {
                    // The client went away.
                }
            }
        }
    }
}
