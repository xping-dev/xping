// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Xping.Cli.Hosting;
using Xping.Cli.Pipeline;
using Xping.Core;
using Xping.Core.Capture;
using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Rerun;
using Xping.Core.Rules.Inputs;
using Xping.Core.Runs;
using Xping.Evidence;
using Xping.Evidence.Capture;
using Xping.Evidence.Results;
using Xping.Evidence.Sessions;
using Xping.Providers;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;

using RunContext = Xping.Session.Models.Runs.RunContext;

namespace Xping.Cli.Capture;

/// <summary>
/// <c>xping capture</c> (Spec 080 §4): runs the test command, reads its results, re-runs the failed
/// tests and writes every attempt as a capture group. The exit code is the test command's: nothing
/// after it started can change it (Q29, Q30).
/// </summary>
internal sealed partial class CapturePipeline
{
    private const string Prefix = "xping capture: ";

    private readonly CliContext _cli;
    private readonly CaptureServices _services;
    private readonly GitRunner _git;
    private readonly ResultStage _results;
    private readonly List<Diagnostic> _raised = [];
    private readonly Lock _gate = new();

    // Guarded by _gate: a signal never reaches a child that is no longer registered (and so disposed).
    private IChildProcess? _running;
    private int? _lastSignal;
    private bool _signalledRunning;
    private ICaptureSignals? _signals;
    private volatile bool _cancelled;

    public CapturePipeline(CliContext cli, CaptureServices services, GitRunner git)
    {
        ArgumentNullException.ThrowIfNull(cli);
        _cli = cli;
        _services = services;
        _git = git;
        _results = new ResultStage(cli, git);
    }

    /// <summary>The pipeline over <paramref name="cli"/>'s services, as the command runs it.</summary>
    public static CapturePipeline Create(CliContext cli)
    {
        ArgumentNullException.ThrowIfNull(cli);
        return new CapturePipeline(cli, cli.Capture, new GitRunner());
    }

    /// <summary>Every diagnostic raised, in order.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics => _raised;

    /// <summary>Runs <c>capture</c>.</summary>
    /// <param name="options">The options.</param>
    /// <param name="cancellationToken">The CLI's token. <c>capture</c> never enters a cooperative section, so it isn't cancelled by Ctrl+C.</param>
    /// <returns>The test command's exit code; 126, 127 when it couldn't start; 70 for a bug before it started.</returns>
    [SuppressMessage("Design", "CA1031", Justification = "Spec 080 §9: a failure before the command starts is exit 70, after it a warning; the exit code is never lost to an exception.")]
    public async Task<int> RunAsync(CaptureOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        Setup setup;
        try
        {
            setup = await PrepareAsync(options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Raise(DiagnosticCodes.Create(DiagnosticCodes.InternalError, $"{ex.GetType().FullName}: {ex.Message}"));
            LogDetail(ex);
            return ExitCodes.InternalError;
        }

        _signals = _services.SignalsFor(_cli.CancelKeys);
        using IDisposable listening = _signals.Listen(OnSignal);

        // §4.2: the first run. Its code is the answer, from here on.
        ProgramLookupResult program = _services.Lookup(options.Command[0], setup.WorkingDirectory);
        if (program.Path is null)
        {
            Say(Redaction.Scrub(program.Message));
            return program.ExitCode!.Value;
        }

        DateTime fileStart = _services.FileClock();
        FileSnapshot snapshot = FileSnapshot.Take(fileStart, setup.SourceAtStart);
        long started = _cli.Time.GetTimestamp();
        int exitCode;
        try
        {
            exitCode = await RunChildAsync(
                new ChildStart(program.Path, [.. options.Command.Skip(1)], setup.WorkingDirectory, EmptyStdin: false),
                timeout: null).ConfigureAwait(false) ?? throw new InvalidOperationException("The first run has no timeout.");
        }
        catch (ChildStartException ex)
        {
            Say(Redaction.Scrub($"{options.Command[0]}: {ex.Message}"));
            return ExitCodes.CommandNotExecutable;
        }

        TimeSpan duration = _cli.Time.GetElapsedTime(started);

        // §4.3–§4.8: everything after the run is evidence only.
        try
        {
            // §4.2: only a signal the first run itself got cancels it; a later one is a §4.5 cancel.
            bool firstRunCancelled;
            lock (_gate)
                firstRunCancelled = _signalledRunning;
            await CaptureAsync(options, setup, snapshot, program.Path, exitCode, duration, firstRunCancelled, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Quietly(() =>
            {
                Raise(Failed("capturing the results", $"{ex.GetType().FullName}: {ex.Message}"));
                LogDetail(ex);
            });
        }

        Quietly(() => Say(string.Create(
            CultureInfo.InvariantCulture, $"exit code {exitCode}, the test command's; a pass on re-run never changes it")));
        return exitCode;
    }

    // After the first run nothing may replace its exit code, not even a closed stderr.
    [SuppressMessage("Design", "CA1031", Justification = "Spec 080 §9: the exit code is never lost to an exception.")]
    private static void Quietly(Action write)
    {
        try
        {
            write();
        }
        catch (Exception)
        {
        }
    }

    // §4.1: config, context, HEAD, the result paths at T0. Problems are XPD068; the command still runs.
    private async Task<Setup> PrepareAsync(CaptureOptions options, CancellationToken cancellationToken)
    {
        string workingDirectory = _cli.Workspace.CurrentDirectory;
        string root = workingDirectory;
        bool inGit = false;
        bool gitFailed = false;
        try
        {
            if (_cli.Workspace.FindRepoRoot() is { } found)
            {
                root = found;
                inGit = true;
            }
        }
        catch (WorkspaceException ex)
        {
            // §4.1: without the repository the config and the capture folder are unknown. Nothing is captured.
            Raise(Failed("finding the repository", ex.Message + "; nothing is captured"));
            gitFailed = true;
        }

        XpingConfig? config = XpingConfig.Default;
        ConfigLoadResult loaded = ConfigLoader.Read(Path.Combine(root, ConfigLocation.FileName));
        foreach (Diagnostic warning in loaded.Diagnostics.Where(d => d.Severity != DiagnosticSeverity.Error))
            Raise(warning);
        if (loaded.Config is null || loaded.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            // §4.1: a broken config must not stop the tests (Q29). Nothing is captured.
            Diagnostic first = loaded.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error);
            Raise(Failed("reading .xping.yml", $"{first.Code}: {first.Message}; nothing is captured"));
            config = null;
        }
        else
        {
            config = loaded.Config;
        }

        ProviderResolution resolution = _cli.Providers.Resolve(options.Provider);
        ProviderContext? context = null;
        if (resolution.IsAmbiguous)
        {
            Raise(Failed("detecting the CI provider", resolution.Diagnostics.First(d => d.Code == DiagnosticCodes.ProviderAmbiguous).Message));
        }
        else
        {
            foreach (Diagnostic diagnostic in resolution.Diagnostics)
                Raise(diagnostic.Severity == DiagnosticSeverity.Error ? Failed("reading the CI context", diagnostic.Message) : diagnostic);
            context = resolution.Context;
        }

        string? head = null;
        if (inGit)
        {
            try
            {
                head = HeadConfig.ResolveHead(_git, root, cancellationToken);
            }
            catch (GitException ex)
            {
                Raise(Failed("reading HEAD", ex.Message + "; nothing is captured"));
                gitFailed = true;
            }
        }

        if (gitFailed)
            config = null;

        RunContext? run = context is null ? null : ProviderStamping.Run(context);
        SessionEnvironment environment = ProviderStamping.Environment(context, HostFacts.Current, envOverride: null);
        DateTime startedAt = _cli.Time.GetUtcNow().UtcDateTime;
        Setup setup = new(
            root, workingDirectory, head, config, run, environment,
            config is null ? null : ConfigPrecedence.Results(options.Results, config.Results, root, workingDirectory),
            startedAt, _services.NewId(), []);
        if (setup.Patterns is null)
            return setup;

        try
        {
            return setup with { SourceAtStart = await ListSourceAsync(setup, cancellationToken).ConfigureAwait(false) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or GitException)
        {
            // §4.1: the tests run whatever happens here; without the listing at T0 nothing is captured.
            Raise(Failed("listing the result files", $"{ex.GetType().FullName}: {ex.Message}; nothing is captured"));
            return setup with { Config = null, Patterns = null };
        }
    }

    // §4.3 step 1: the files the patterns match, or with none the store's session files; never groups.
    private async Task<IReadOnlyList<string>> ListSourceAsync(Setup setup, CancellationToken cancellationToken) =>
        [.. (await ListFilesAsync(setup, cancellationToken).ConfigureAwait(false)).Files.Select(f => f.Path)];

    private async Task<ResultListing> ListFilesAsync(Setup setup, CancellationToken cancellationToken)
    {
        ResultListing listing = await _results.Reader.ListAsync(
            setup.Patterns!, setup.WorkingDirectory, explicitStore: null, setup.Run, cancellationToken, captureGroups: false).ConfigureAwait(false);
        if (setup.Patterns!.Patterns.Count > 0)
            return listing;

        // Spec 022 §7's selection is replaced by the time filter: every session file is listed.
        IEvidenceImporter sessions = _cli.Results.Importers.OfType<SessionImporter>().First();
        ListedFile[] stored =
        [
            .. listing.Stores
                .Where(Directory.Exists)
                .SelectMany(store => Directory.EnumerateFiles(store, "session-*.json.gz"))
                .Order(StringComparer.Ordinal)
                .Select(path => new ListedFile(path, sessions, FromLiteral: true, FromWalk: false)),
        ];
        return listing with { Files = [.. listing.Files, .. stored], Stores = [] };
    }

    private async Task CaptureAsync(
        CaptureOptions options,
        Setup setup,
        FileSnapshot snapshot,
        string program,
        int exitCode,
        TimeSpan duration,
        bool firstRunCancelled,
        CancellationToken cancellationToken)
    {
        if (setup.Config is null || setup.Patterns is null)
            return;

        CaptureSummary summary = new()
        {
            CaptureId = setup.CaptureId,
            Producer = new SessionProducer(CaptureSummary.ProducerName, XpingApp.Version),
            State = CaptureState.Rerunning,
            StartedAt = setup.StartedAt,
            EndedAt = setup.StartedAt,
            Run = setup.Run is { } run ? new CaptureRun(run.Provider, run.RunId, run.RunAttempt) : null,
            HeadCommit = setup.Head,
            EnvironmentKey = EnvironmentKey.WithOverride(setup.Environment, options.Env).Key,
            Command = new CaptureCommandResult(Path.GetFileName(program), exitCode, (long)duration.TotalMilliseconds),
            FirstRun = new CaptureFirstRun(0, [], 0),
        };

        // §4.2: a cancel during the first run writes the group, cancelled and empty.
        if (firstRunCancelled)
        {
            WriteGroup(setup, summary with { State = CaptureState.Cancelled }, []);
            return;
        }

        // §4.3.
        ResultListing listing = await ListFilesAsync(setup, cancellationToken).ConfigureAwait(false);
        ListedFile[] written = [.. listing.Files.Where(f => snapshot.WrittenDuring(f.Path))];
        foreach (Diagnostic diagnostic in listing.Diagnostics.Where(d => d.Code != DiagnosticCodes.ResultPatternMatchedNothing))
            Raise(diagnostic);

        ResultListing firstRunFiles = new(written, [], [], []);
        ImportContext import = new(setup.Run, setup.Environment, setup.Root, _cli.Time, Lookup(firstRunFiles, setup, cancellationToken), options.Env);
        ResultRead read = await _results.Reader.ImportAsync(firstRunFiles, import, cancellationToken).ConfigureAwait(false);
        foreach (Diagnostic diagnostic in read.Diagnostics)
            Raise(diagnostic);

        TestSession[] sessions = [.. read.Inputs.Select(i => i.Session).DistinctBy(s => s.SessionId)];
        int files = read.Files.Count(f => f.State == ResultFileState.Imported);
        if (sessions.Length == 0)
        {
            Raise(DiagnosticCodes.Create(DiagnosticCodes.CaptureNoResults, NoResultsMessage(setup)));
            WriteGroup(setup, summary with { State = CaptureState.Complete, FirstRun = new CaptureFirstRun(files, [], 0) }, []);
            return;
        }

        TestRun firstRun = RunAssembler.Assemble(read.Inputs).Run;
        IReadOnlyList<FailedTest> failed = RerunSelection.FailedTests(firstRun);
        summary = summary with { FirstRun = new CaptureFirstRun(files, [], failed.Count) };
        if (WriteGroup(setup, summary, sessions) is not { } group)
            return;

        summary = group.Summary;
        if (failed.Count == 0 || options.MaxTests == 0 || options.Reruns == 0)
        {
            Finish(group, summary with { State = CaptureState.Complete });
            return;
        }

        // §4.4, §4.5.
        CaptureRerun rerun = await RerunAsync(options, setup, written, failed, duration, group, cancellationToken).ConfigureAwait(false);
        Finish(group, summary with { State = _cancelled ? CaptureState.Cancelled : CaptureState.Complete, Rerun = rerun });
    }

    private async Task<CaptureRerun> RerunAsync(
        CaptureOptions options,
        Setup setup,
        ListedFile[] firstRunFiles,
        IReadOnlyList<FailedTest> failed,
        TimeSpan firstRunDuration,
        WrittenGroup group,
        CancellationToken cancellationToken)
    {
        string temp = Path.Combine(_services.TempRoot, "xping-capture-" + setup.CaptureId.ToString("N"));
        string workingDirectory = Path.GetRelativePath(setup.Root, setup.WorkingDirectory).Replace('\\', '/');
        RerunRequest Request(IReadOnlyList<RerunTest> tests, int attempt) => new(
            options.Command, tests, Path.Combine(temp, attempt.ToString(CultureInfo.InvariantCulture)),
            workingDirectory == "." ? "" : workingDirectory, DotnetMode(setup.WorkingDirectory), setup.Config!.Capture.RerunCommand);

        CaptureChoice choice = RerunSelection.Choose(failed, tests => RerunPlanner.Plan(Request(tests, 1)), options.MaxTests);
        Dictionary<FailedTest, CaptureNotReRunReason> notReRun = [];
        if (choice.Plan.Unavailable is { } unavailable)
        {
            foreach (Diagnostic diagnostic in UnavailableDiagnostics(choice.Plan, unavailable))
                Raise(diagnostic);
            foreach (FailedTest test in failed)
                notReRun[test] = CaptureNotReRunReason.Unavailable;
            return Rerun(choice, [], notReRun);
        }

        if (choice.Skipped.Count > 0)
            Raise(SkippedDiagnostic(choice.Skipped));
        HashSet<string> capped = new(choice.Capped, StringComparer.Ordinal);
        Dictionary<string, CaptureNotReRunReason> skipped = choice.Skipped.ToDictionary(s => s.Key, s => Reason(s.Reason), StringComparer.Ordinal);
        foreach (FailedTest test in failed)
        {
            if (skipped.TryGetValue(test.Key, out CaptureNotReRunReason reason))
                notReRun[test] = reason;
            else if (capped.Contains(test.Key))
                notReRun[test] = CaptureNotReRunReason.TestCap;
        }

        Say(string.Create(
            CultureInfo.InvariantCulture,
            $"{Count(failed.Count, "test")} failed; re-running {choice.Selected.Count} (--max-tests {options.MaxTests}), up to {Count(options.Reruns, "time")}"));

        List<CaptureAttempt> attempts = [];
        Dictionary<FailedTest, int> highest = [];
        ResultFileMover mover = new();
        List<string> problems = [];
        TimeSpan budget = TimeSpan.FromSeconds(options.RerunTimeout ?? Math.Max(60, Math.Ceiling(firstRunDuration.TotalSeconds)));
        long? budgetStart = null;
        try
        {
            for (int k = 1; k <= options.Reruns; k++)
            {
                TimeSpan? left = budgetStart is { } s ? budget - _cli.Time.GetElapsedTime(s) : budget;
                if (_cancelled || left <= TimeSpan.Zero)
                {
                    MarkMissing(choice.Selected, notReRun, _cancelled ? CaptureNotReRunReason.Cancelled : CaptureNotReRunReason.TimeCap);
                    break;
                }

                RerunPlan plan = RerunPlanner.Plan(Request(RerunSelection.RerunTests(choice.Selected), k));
                if (k == 1 && plan.Invocations.Any(i => i.ResultsDirectory is null))
                {
                    mover.SaveFirstRun(firstRunFiles.Select(f => f.Path), Path.Combine(temp, "first-run"), setup.Root, problems);
                    RaiseMoves(problems);
                }

                budgetStart ??= _cli.Time.GetTimestamp();
                (CaptureAttempt attempt, AttemptEvidence evidence) = await AttemptAsync(
                    k, plan, setup, choice.Selected, highest, temp, budget, budgetStart.Value, group, cancellationToken).ConfigureAwait(false);
                attempts.Add(attempt);
                foreach ((FailedTest test, CaptureNotReRunReason reason) in evidence.Missing)
                    notReRun.TryAdd(test, reason);
                Say(AttemptLine(k, evidence, attempt.DurationMs));
            }
        }
        finally
        {
            mover.RestoreFirstRun(Path.Combine(temp, "displaced"), problems);
            RaiseMoves(problems);
            DeleteTemp(temp, mover.RestoreFailed);
        }

        return Rerun(choice, attempts, notReRun);
    }

    private async Task<(CaptureAttempt Attempt, AttemptEvidence Evidence)> AttemptAsync(
        int k,
        RerunPlan plan,
        Setup setup,
        IReadOnlyList<FailedTest> selected,
        Dictionary<FailedTest, int> highest,
        string temp,
        TimeSpan budget,
        long budgetStart,
        WrittenGroup group,
        CancellationToken cancellationToken)
    {
        DateTime attemptStart = _cli.Time.GetUtcNow().UtcDateTime;
        long started = _cli.Time.GetTimestamp();
        List<InvocationResult> results = [];
        List<CaptureInvocation> invocations = [];
        CaptureInvocationState? stopped = null;
        for (int n = 0; n < plan.Invocations.Count; n++)
        {
            RerunInvocation invocation = plan.Invocations[n];
            TimeSpan left = budget - _cli.Time.GetElapsedTime(budgetStart);
            stopped ??= _cancelled ? CaptureInvocationState.Cancelled : left <= TimeSpan.Zero ? CaptureInvocationState.TimedOut : null;
            if (stopped is { } state)
            {
                results.Add(new InvocationResult(invocation, state, []));
                invocations.Add(new CaptureInvocation(invocation.Scope, invocation.Keys.Count, state, null, null));
                continue;
            }

            (InvocationResult result, CaptureInvocation entry) = await InvokeAsync(
                invocation, k, n + 1, setup, left, temp, cancellationToken).ConfigureAwait(false);
            results.Add(result);
            invocations.Add(entry);
            if (result.State is CaptureInvocationState.TimedOut or CaptureInvocationState.Cancelled)
                stopped = result.State;
        }

        AttemptEvidence evidence = RerunEvidence.Of(selected, results, highest);
        DateTime attemptEnd = _cli.Time.GetUtcNow().UtcDateTime;
        List<string> names = [];
        foreach (TestSession session in CaptureAttemptSession.Build(evidence, XpingApp.Version, _services.NewId, attemptStart, attemptEnd, setup.Run))
        {
            if (Write(() => group.Writer.WriteSession(session, attemptEnd), "writing a re-run session") is { } name)
                names.Add(name);
        }

        return (new CaptureAttempt(k, names, (long)_cli.Time.GetElapsedTime(started).TotalMilliseconds, invocations), evidence);
    }

    // §4.5 step 2: one invocation, with its state; its results read when it ran.
    private async Task<(InvocationResult Result, CaptureInvocation Entry)> InvokeAsync(
        RerunInvocation invocation, int k, int n, Setup setup, TimeSpan left, string temp, CancellationToken cancellationToken)
    {
        InvocationResult NotRun(CaptureInvocationState state) => new(invocation, state, []);
        LogInvocation(invocation);

        ProgramLookupResult program = _services.Lookup(invocation.Argv[0], setup.WorkingDirectory);
        if (program.Path is null)
            return (NotRun(CaptureInvocationState.NotStarted), new CaptureInvocation(invocation.Scope, invocation.Keys.Count, CaptureInvocationState.NotStarted, null, null));
        if (ProgramLookup.IsBatchFile(program.Path) && !invocation.CmdSafe)
            return (NotRun(CaptureInvocationState.NotCmdSafe), new CaptureInvocation(invocation.Scope, invocation.Keys.Count, CaptureInvocationState.NotCmdSafe, null, null));

        // In place (no {results}): the first run's source, written during this invocation, is its results.
        FileSnapshot? inPlace = invocation.ResultsDirectory is null
            ? FileSnapshot.Take(_services.FileClock(), (await ListFilesAsync(setup, cancellationToken).ConfigureAwait(false)).Files.Select(f => f.Path))
            : null;
        if (invocation.ResultsDirectory is { } directory)
            Directory.CreateDirectory(directory);

        // A signal during the listing above: nothing more starts (one during the start is forwarded).
        if (_cancelled)
            return (NotRun(CaptureInvocationState.Cancelled), new CaptureInvocation(invocation.Scope, invocation.Keys.Count, CaptureInvocationState.Cancelled, null, null));

        long started = _cli.Time.GetTimestamp();
        int? exitCode;
        try
        {
            exitCode = await RunChildAsync(
                new ChildStart(program.Path, [.. invocation.Argv.Skip(1)], setup.WorkingDirectory, EmptyStdin: true), left).ConfigureAwait(false);
        }
        catch (ChildStartException ex)
        {
            Raise(Failed("starting a re-run", $"{invocation.Argv[0]}: {ex.Message}"));
            return (NotRun(CaptureInvocationState.NotStarted), new CaptureInvocation(invocation.Scope, invocation.Keys.Count, CaptureInvocationState.NotStarted, null, null));
        }

        long durationMs = (long)_cli.Time.GetElapsedTime(started).TotalMilliseconds;
        CaptureInvocationState state = exitCode is null ? CaptureInvocationState.TimedOut
            : _cancelled ? CaptureInvocationState.Cancelled
            : CaptureInvocationState.Ran;

        IReadOnlyList<TestSession> sessions = [];
        if (inPlace is not null)
        {
            // Moved aside whatever happened, so a partial re-run file never stays where `results` looks.
            ListedFile[] files = [.. (await ListFilesAsync(setup, cancellationToken).ConfigureAwait(false)).Files.Where(f => inPlace.WrittenDuring(f.Path))];
            if (state == CaptureInvocationState.Ran)
                sessions = await ImportAsync(new ResultListing(files, [], [], []), setup, cancellationToken).ConfigureAwait(false);
            List<string> problems = [];
            _ = ResultFileMover.MoveAside(files.Select(f => f.Path), Path.Combine(temp, k.ToString(CultureInfo.InvariantCulture), n.ToString(CultureInfo.InvariantCulture)), setup.Root, problems);
            RaiseMoves(problems);
        }
        else if (state == CaptureInvocationState.Ran)
        {
            ResultPatterns walk = new([invocation.ResultsDirectory!], setup.WorkingDirectory, FromCommandLine: true);
            ResultListing listing = await _results.Reader.ListAsync(walk, setup.WorkingDirectory, null, setup.Run, cancellationToken, captureGroups: false).ConfigureAwait(false);
            sessions = await ImportAsync(listing with { Stores = [], Groups = [] }, setup, cancellationToken).ConfigureAwait(false);
        }

        return (new InvocationResult(invocation, state, sessions),
            new CaptureInvocation(invocation.Scope, invocation.Keys.Count, state, state == CaptureInvocationState.Ran ? exitCode : null, durationMs));
    }

    private async Task<IReadOnlyList<TestSession>> ImportAsync(ResultListing listing, Setup setup, CancellationToken cancellationToken)
    {
        ImportContext import = new(setup.Run, setup.Environment, setup.Root, _cli.Time, Lookup(listing, setup, cancellationToken), null);
        ResultRead read = await _results.Reader.ImportAsync(listing, import, cancellationToken).ConfigureAwait(false);

        // A re-run's import problems go to the verbose log: the first run's were printed.
        if (_cli.Log.IsEnabled(LogLevel.Information))
        {
            foreach (Diagnostic diagnostic in read.Diagnostics)
            {
                string message = Redaction.Scrub(diagnostic.Message);
                LogDiagnostic(_cli.Log, diagnostic.Code, message);
            }
        }
        return [.. read.Inputs.Select(i => i.Session).DistinctBy(s => s.SessionId)];
    }

    // Spec 012 §9.1: JUnit and TRX get the first run's lookup, so a re-run's keys match its first run's.
    private FingerprintLookup? _lookup;

    private FingerprintLookup? Lookup(ResultListing listing, Setup setup, CancellationToken cancellationToken)
    {
        if (!listing.HasJUnitOrTrx || !setup.InGit)
            return _lookup;
        if (_lookup is null)
        {
            List<Diagnostic> diagnostics = [];
            ResultRequest request = new(
                setup.Patterns!, setup.WorkingDirectory, null, setup.Run, setup.Environment, null, setup.Root,
                new ClassificationOptions(setup.Config!.Analysis, _cli.Analyzers.Analyzers.SelectMany(a => a.Languages).ToHashSet(StringComparer.Ordinal)));
            _lookup = _results.Scan(request, diagnostics, cancellationToken);
            foreach (Diagnostic diagnostic in diagnostics)
                Raise(diagnostic);
        }

        return _lookup;
    }

    // Starts a child and waits for it. Null when the timeout killed it.
    private async Task<int?> RunChildAsync(ChildStart start, TimeSpan? timeout)
    {
        IChildProcess child = _services.Processes.Start(start);
        using (child)
        {
            lock (_gate)
            {
                _running = child;

                // A signal that came while the child was starting never reached it, nor the terminal's group.
                if (_cancelled && _lastSignal is { } pending)
                {
                    _signalledRunning = true;
                    if (OperatingSystem.IsWindows())
                        child.KillTree();
                    else
                        child.Signal(pending);
                }
            }

            try
            {
                if (timeout is not { } limit)
                    return await child.WaitAsync(CancellationToken.None).ConfigureAwait(false);

                using CancellationTokenSource budget = new(limit, _cli.Time);
                try
                {
                    return await child.WaitAsync(budget.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (budget.IsCancellationRequested)
                {
                    child.KillTree();
                    _ = await child.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                    return null;
                }
            }
            finally
            {
                lock (_gate)
                    _running = null;
            }
        }
    }

    // §4.2: a signal is a cancel. SIGTERM, SIGHUP and SIGQUIT reach the running child; SIGINT only when
    // the terminal's process group didn't already deliver it.
    private void OnSignal(int signal)
    {
        lock (_gate)
        {
            _lastSignal = signal;
            _cancelled = true;
            if (_running is not { } child)
                return;
            _signalledRunning = true;
            if (OperatingSystem.IsWindows())
                return;
            if (signal != Signals.Interrupt || !_signals!.InForeground())
                child.Signal(signal);
        }
    }

    private WrittenGroup? WriteGroup(Setup setup, CaptureSummary summary, IReadOnlyList<TestSession> sessions)
    {
        string folder = CaptureGroups.FolderOf(setup.Root);
        IReadOnlyList<string> notPruned = CaptureGroupWriter.Prune(folder, setup.Run);
        if (notPruned.Count > 0)
            Raise(Failed("pruning old capture groups", string.Join("; ", notPruned)));

        if (Write(() => CaptureGroupWriter.Create(folder, setup.StartedAt, setup.CaptureId), "creating the capture group") is not { } writer)
            return null;

        DateTime now = _cli.Time.GetUtcNow().UtcDateTime;
        List<string> names = [];
        foreach (TestSession session in sessions)
        {
            if (Write(() => writer.WriteSession(session, now), "writing a first-run session") is { } name)
                names.Add(name);
        }

        CaptureSummary written = summary with { EndedAt = now, FirstRun = summary.FirstRun with { Sessions = names } };
        _ = Write(() => { writer.WriteSummary(written); return ""; }, "writing summary.json");
        WrittenGroup group = new(writer, written);
        if (summary.State != CaptureState.Rerunning)
            Finish(group, written);
        return group;
    }

    private void Finish(WrittenGroup group, CaptureSummary summary)
    {
        CaptureSummary final = summary with { EndedAt = _cli.Time.GetUtcNow().UtcDateTime };
        _ = Write(() => { group.Writer.WriteSummary(final); return ""; }, "writing summary.json");
        int sessions = final.FirstRun.Sessions.Count + (final.Rerun?.Attempts.Sum(a => a.Sessions.Count) ?? 0);
        string where = Path.GetRelativePath(_cli.Workspace.CurrentDirectory, group.Writer.Directory).Replace('\\', '/');
        Say($"wrote {where} ({Count(sessions, "session")})");
    }

    private T? Write<T>(Func<T> write, string step)
        where T : class
    {
        try
        {
            return write();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Raise(Failed(step, ex.Message));
            return null;
        }
    }

    private void DeleteTemp(string temp, bool keepFirstRun)
    {
        if (!Directory.Exists(temp))
            return;
        try
        {
            if (!keepFirstRun)
            {
                Directory.Delete(temp, recursive: true);
                return;
            }

            foreach (string entry in Directory.EnumerateFileSystemEntries(temp).Where(e => Path.GetFileName(e) != "first-run"))
            {
                if (Directory.Exists(entry))
                    Directory.Delete(entry, recursive: true);
                else
                    File.Delete(entry);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_cli.Log.IsEnabled(LogLevel.Information))
            {
                string message = Redaction.Scrub($"{temp} not deleted: {ex.Message}");
                LogDiagnostic(_cli.Log, "temp", message);
            }
        }
    }

    private void RaiseMoves(List<string> problems)
    {
        foreach (string problem in problems)
            Raise(Failed("moving a result file", problem));
        problems.Clear();
    }

    private static void MarkMissing(IEnumerable<FailedTest> tests, Dictionary<FailedTest, CaptureNotReRunReason> notReRun, CaptureNotReRunReason reason)
    {
        foreach (FailedTest test in tests)
            notReRun.TryAdd(test, reason);
    }

    private CaptureRerun Rerun(CaptureChoice choice, IReadOnlyList<CaptureAttempt> attempts, Dictionary<FailedTest, CaptureNotReRunReason> notReRun)
    {
        CaptureNotReRun[] missing =
        [
            .. notReRun
                .Select(p => new CaptureNotReRun(p.Key.Key, p.Key.Target, p.Key.Assembly, p.Value))
                .Distinct()
                .OrderBy(n => n.Key, StringComparer.Ordinal)
                .ThenBy(n => n.Target, StringComparer.Ordinal)
                .ThenBy(n => n.Assembly, StringComparer.Ordinal),
        ];
        if (missing.Length > 0 && choice.Plan.Unavailable is null)
            Raise(NotReRunDiagnostic(missing));

        return new CaptureRerun
        {
            Runner = choice.Plan.Runner,
            Unavailable = choice.Plan.Unavailable?.Reason,
            SelectedTests = choice.Selected.Count,
            Attempts = attempts,
            NotReRun = missing,
        };
    }

    private static string AttemptLine(int k, AttemptEvidence evidence, long durationMs)
    {
        int passed = evidence.Found.Count(e => e.Executions[^1].Outcome == TestOutcome.Passed);
        int failed = evidence.Found.Count(e => e.Executions[^1].Outcome is TestOutcome.Failed or TestOutcome.Timeout);
        StringBuilder line = new();
        line.Append(CultureInfo.InvariantCulture, $"attempt {k}: {passed} passed, {failed} failed");
        if (evidence.Missing.Count > 0)
            line.Append(CultureInfo.InvariantCulture, $", {evidence.Missing.Count} without a result");
        line.Append(CultureInfo.InvariantCulture, $" ({Math.Round(durationMs / 1000.0)} s)");
        return line.ToString();
    }

    private static string NoResultsMessage(Setup setup) =>
        setup.Patterns!.Patterns.Count > 0
            ? $"The test command wrote no result file `capture` could read where `results` looks ({string.Join(", ", setup.Patterns.Patterns)}). Make it write TRX, JUnit or SDK sessions there."
            : "The test command wrote no result file `capture` could read: no `results` patterns, and no SDK session in the store. Set `results` in .xping.yml or pass --results, and make the command write TRX or JUnit there.";

    // Spec 081 §8's messages.
    private static IEnumerable<Diagnostic> UnavailableDiagnostics(RerunPlan plan, RerunUnavailable unavailable)
    {
        const string Hint = "; set capture.rerunCommand in .xping.yml";
        if (unavailable.Reason == RerunUnavailableReason.InvalidTemplate)
        {
            foreach (string error in unavailable.TemplateErrors)
                yield return DiagnosticCodes.Create(DiagnosticCodes.RerunUnavailable, $"can't re-run failed tests: capture.rerunCommand: {error}", ConfigLocation.FileName);
            yield break;
        }

        yield return DiagnosticCodes.Create(DiagnosticCodes.RerunUnavailable, unavailable.Reason switch
        {
            RerunUnavailableReason.UnknownRunner => $"can't re-run failed tests: '{unavailable.Program}' is not a test runner Xping knows{Hint}",
            RerunUnavailableReason.NotBuilt => $"can't re-run failed tests: re-runs for {Camel(plan.Runner.ToString())} are not built yet{Hint}",
            _ => $"can't re-run failed tests: there is no command{Hint}",
        });
    }

    private static Diagnostic SkippedDiagnostic(IReadOnlyList<RerunSkip> skipped)
    {
        string reasons = string.Join(", ", skipped.GroupBy(s => s.Reason).OrderBy(g => g.Key).Select(g => g.Count() + " " + (g.Key switch
        {
            RerunSkipReason.Indistinct => g.Count() == 1 ? "is indistinct" : "are indistinct",
            RerunSkipReason.CustomName => g.Count() == 1 ? "has a custom display name" : "have a custom display name",
            RerunSkipReason.TooLong => g.Count() == 1 ? "would make a command line too long" : "would make command lines too long",
            _ => g.Count() == 1 ? "has no value for a template placeholder" : "have no value for a template placeholder",
        })));
        return DiagnosticCodes.Create(
            DiagnosticCodes.RerunTestsSkipped,
            $"{Count(skipped.Count, "failed test")} can't be re-run: {reasons} ({FirstKeys(skipped.Select(s => s.Key))})");
    }

    private static Diagnostic NotReRunDiagnostic(CaptureNotReRun[] missing)
    {
        string reasons = string.Join(", ", missing.GroupBy(m => m.Reason).OrderBy(g => g.Key).Select(g => $"{Camel(g.Key.ToString())} {g.Count()}"));
        return DiagnosticCodes.Create(
            DiagnosticCodes.TestsNotReRun,
            $"{Count(missing.Length, "failed test")} got no re-run in some attempt: {reasons} ({FirstKeys(missing.Select(m => m.Key))})");
    }

    private static CaptureNotReRunReason Reason(RerunSkipReason reason) => reason switch
    {
        RerunSkipReason.Indistinct => CaptureNotReRunReason.Indistinct,
        RerunSkipReason.CustomName => CaptureNotReRunReason.CustomName,
        RerunSkipReason.TooLong => CaptureNotReRunReason.TooLong,
        _ => CaptureNotReRunReason.NoValue,
    };

    private static string FirstKeys(IEnumerable<string> keys)
    {
        string[] distinct = [.. keys.Distinct(StringComparer.Ordinal)];
        return string.Join(", ", distinct.Take(5)) + (distinct.Length > 5 ? ", …" : "");
    }

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    private static string Count(int n, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{n} {noun}{(n == 1 ? "" : "s")}");

    private static DotnetTestMode DotnetMode(string directory)
    {
        for (DirectoryInfo? current = new(directory); current is not null; current = current.Parent)
        {
            string path = Path.Combine(current.FullName, "global.json");
            if (File.Exists(path))
            {
                try
                {
                    return DotnetTestModes.FromGlobalJson(File.ReadAllText(path));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return DotnetTestModes.FromGlobalJson(null);
                }
            }
        }

        return DotnetTestModes.FromGlobalJson(null);
    }

    private static Diagnostic Failed(string step, string reason) => DiagnosticCodes.Create(
        DiagnosticCodes.CaptureFailed, $"capture failed while {step}: {reason}. The exit code is the test command's.");

    // One progress line on stderr (§7).
    private void Say(string line) => DiagnosticPrinter.WriteLine(_cli.Error, Prefix + line);

    private void Raise(Diagnostic diagnostic)
    {
        Diagnostic scrubbed = diagnostic with { Message = Redaction.Scrub(diagnostic.Message) };
        _raised.Add(scrubbed);
        DiagnosticPrinter.Write(_cli.Error, scrubbed);
        _cli.Printed.Add(scrubbed);
    }

    private void LogDetail(Exception ex)
    {
        if (_cli.Log.IsEnabled(LogLevel.Information))
        {
            string detail = Redaction.Scrub(ex.ToString());
            LogInternal(_cli.Log, detail);
        }
    }

    private void LogInvocation(RerunInvocation invocation)
    {
        if (_cli.Log.IsEnabled(LogLevel.Information))
        {
            string argv = Redaction.Scrub(string.Join(' ', invocation.Argv));
            LogArgv(_cli.Log, argv);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "capture: {Detail}")]
    private static partial void LogInternal(ILogger logger, string detail);

    [LoggerMessage(Level = LogLevel.Information, Message = "capture: re-run {Argv}")]
    private static partial void LogArgv(ILogger logger, string argv);

    [LoggerMessage(Level = LogLevel.Information, Message = "capture: {Code} {Message}")]
    private static partial void LogDiagnostic(ILogger logger, string code, string message);

    private sealed record WrittenGroup(CaptureGroupWriter Writer, CaptureSummary Summary);

    private sealed record Setup(
        string Root,
        string WorkingDirectory,
        string? Head,
        XpingConfig? Config,
        RunContext? Run,
        SessionEnvironment Environment,
        ResultPatterns? Patterns,
        DateTime StartedAt,
        Guid CaptureId,
        IReadOnlyList<string> SourceAtStart)
    {
        public bool InGit => Head is not null;
    }
}
