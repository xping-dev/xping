// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Capture;
using Xping.Core;
using Xping.Providers;
using Xping.Session.Models.Executions;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Tests.Capture;

public sealed class CaptureCommandTests : IDisposable
{
    private const string Total = "Acme.Tests.CartTests.Total";
    private const string Adds = "Acme.Tests.CartTests.Adds";

    private readonly CaptureHarness _h = new();

    public void Dispose() => _h.Dispose();

    // A first run with one failure, re-run by the template; the re-runs give `outcomes`.
    private CaptureRun FailOnceThen(params string[] outcomes)
    {
        _h.Processes.Then(_h.FirstRun(1, (Adds, "passed"), (Total, "failed")));
        foreach (string outcome in outcomes)
            _h.Processes.Then(CaptureHarness.Rerun((Total, outcome)));
        return _h.Run("--reruns", outcomes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), "--", "runner");
    }

    [Fact]
    public void NoCommandIsAUsageError()
    {
        foreach (string[] args in new[] { Array.Empty<string>(), ["--"], ["runner"], ["runner", "--", "x"] })
        {
            CaptureRun run = _h.Run(args);
            Assert.Equal(ExitCodes.UsageError, run.ExitCode);
            Assert.Contains("put the test command after --", run.Error, StringComparison.Ordinal);
        }

        Assert.Empty(_h.Processes.Starts);
    }

    [Fact]
    public void CaptureOptionsAfterTheSeparatorGoToTheCommand()
    {
        _h.Processes.Then(_ => FakeChild.Exits(0));

        CaptureRun run = _h.Run("--", "runner", "--max-tests", "3", "--");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(["--max-tests", "3", "--"], _h.Processes.Starts[0].Arguments);
    }

    [Theory]
    [InlineData("--max-tests", "1001")]
    [InlineData("--max-tests", "-1")]
    [InlineData("--reruns", "11")]
    [InlineData("--rerun-timeout", "0")]
    [InlineData("--rerun-timeout", "86401")]
    public void BadCapValuesAreUsageErrors(string option, string value)
    {
        CaptureRun run = _h.Run(option, value, "--", "runner");

        Assert.Equal(ExitCodes.UsageError, run.ExitCode);
        Assert.Contains("put the test command after --", run.Error, StringComparison.Ordinal);
        Assert.Empty(_h.Processes.Starts);
    }

    [Fact]
    public void AnInvalidConfigWarnsAndStillRunsTheCommand()
    {
        _h.Write(".xping.yml", "schemaVersion: \"1.0\"\nresults: [\n");
        _h.Processes.Then(_h.FirstRun(3, (Total, "failed")));

        CaptureRun run = _h.Run("--", "runner");

        Assert.Equal(3, run.ExitCode);
        Assert.True(run.Has("capture failed while reading .xping.yml"));
        Assert.Empty(_h.Groups());
    }

    [Fact]
    public void AGitFailureWarnsAndCapturesNothing()
    {
        _h.GitFailure = "detected dubious ownership in repository";
        _h.Processes.Then(_h.FirstRun(1, (Total, "failed")));

        CaptureRun run = _h.Run("--", "runner");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("capture failed while finding the repository: detected dubious ownership", run.Error, StringComparison.Ordinal);
        Assert.Single(_h.Processes.Starts);
        Assert.Empty(_h.Groups());
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void AnUnreadableResultFolderWarnsAndStillRunsTheCommand()
    {
        if (OperatingSystem.IsWindows())
            Assert.Skip("Unix permissions.");
        // No results patterns: the store is listed, and it can't be.
        using CaptureHarness h = new(results: "");
        _ = Directory.CreateDirectory(Path.Combine(h.Root, ".git"));
        string locked = Directory.CreateDirectory(Path.Combine(h.Root, ".xping", "sessions")).FullName;
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            h.Processes.Then(h.FirstRun(1, (Total, "failed")));

            CaptureRun run = h.Run("--", "runner");

            Assert.Equal(1, run.ExitCode);
            Assert.Single(h.Processes.Starts);
            Assert.Contains("capture failed while listing the result files", run.Error, StringComparison.Ordinal);
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void NoResultsIsXPD067()
    {
        _h.Processes.Then(_ => FakeChild.Exits(1));

        CaptureRun run = _h.Run("--", "runner");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("TestResults/*.xml", run.Error, StringComparison.Ordinal);
        Assert.Equal(0, run.Summary["firstRun"]!["files"]!.GetValue<int>());
        Assert.Empty(run.Sessions());
    }

    [Fact]
    public void AFirstRunOnlyFailureIsReRunAndTheExitCodeStays()
    {
        CaptureRun run = FailOnceThen("passed", "passed");

        Assert.Equal(1, run.ExitCode);
        Assert.Equal(3, run.Sessions().Length);
        Assert.Equal("complete", run.Summary["state"]!.GetValue<string>());
        Assert.Equal(2, run.Summary["rerun"]!["attempts"]!.AsArray().Count);
        Assert.Contains("exit code 1, the test command's", run.Error, StringComparison.Ordinal);
        TestExecution[] reruns = [.. run.Sessions().SelectMany(s => s.Executions).Where(e => e.Attempt.Origin == AttemptOrigin.XpingRerun)];
        Assert.Equal([2, 3], reruns.Select(e => e.Attempt.Number));
    }

    [Fact]
    public void OnlyFilesWrittenDuringTheRunAreRead()
    {
        _h.Write("TestResults/old.xml", CaptureHarness.JUnit(("Acme.Tests.Old.Fails", "failed")));
        File.SetLastWriteTimeUtc(Path.Combine(_h.Root, "TestResults", "old.xml"), DateTime.UtcNow.AddHours(-1));
        _h.Processes.Then(_h.FirstRun(0, (Adds, "passed")));

        CaptureRun run = _h.Run("--", "runner");

        Assert.Equal(1, run.Summary["firstRun"]!["files"]!.GetValue<int>());
        Assert.DoesNotContain(run.Sessions().SelectMany(s => s.Executions), e => e.Identity.Key.Contains("Old", StringComparison.Ordinal));
    }

    [Fact]
    public void ASecondCaptureReadsItsOwnFiles()
    {
        _h.Processes.Then(_ =>
        {
            _h.Write("TestResults/a.xml", CaptureHarness.JUnit((Adds, "passed")));
            return FakeChild.Exits(0);
        });
        _ = _h.Run("--", "runner");
        _h.Processes.Then(_ =>
        {
            _h.Write("TestResults/b.xml", CaptureHarness.JUnit((Total, "passed")));
            return FakeChild.Exits(0);
        });
        _h.Time.Advance(TimeSpan.FromSeconds(2));
        CaptureRun second = _h.Run("--", "runner");

        string newest = _h.Groups()[^1];
        Assert.Equal(2, _h.Groups().Length);
        string summary = File.ReadAllText(Path.Combine(_h.CaptureFolder, newest, "summary.json"));
        Assert.Contains("\"files\": 1", summary, StringComparison.Ordinal);
        Assert.Equal(0, second.ExitCode);
    }

    [Fact]
    public void TheGroupIsWrittenBeforeReRuns()
    {
        string? seen = null;
        _h.Processes.Then(_h.FirstRun(1, (Total, "failed"))).Then(start =>
        {
            string group = Assert.Single(_h.Groups());
            seen = File.ReadAllText(Path.Combine(_h.CaptureFolder, group, "summary.json"));
            Assert.Single(Directory.GetFiles(Path.Combine(_h.CaptureFolder, group), "session-*.json.gz"));
            CaptureHarness.WriteRerun(start, (Total, "passed"));
            return FakeChild.Exits(0);
        });

        _ = _h.Run("--reruns", "1", "--", "runner");

        Assert.Contains("\"state\": \"rerunning\"", seen, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTimeBudgetKillsTheRunningInvocation()
    {
        _h.Processes.Then(_h.FirstRun(1, (Total, "failed")))
            .Then(_ => FakeChild.Hangs(onTimedWait: () => _h.Time.Advance(TimeSpan.FromSeconds(6))));

        CaptureRun run = _h.Run("--rerun-timeout", "5", "--", "runner");

        Assert.Equal(1, run.ExitCode);
        Assert.True(_h.Processes.Children[1].Killed);
        Assert.Equal("timedOut", run.Summary["rerun"]!["attempts"]![0]!["invocations"]![0]!["state"]!.GetValue<string>());
        Assert.Equal("timeCap", run.Summary["rerun"]!["notReRun"]![0]!["reason"]!.GetValue<string>());
        Assert.Equal(2, _h.Processes.Starts.Count);
        Assert.Contains("1 failed test got no re-run in some attempt: timeCap 1", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void NoInvocationStartsAfterTheBudget()
    {
        _h.Processes.Then(_h.FirstRun(1, (Adds, "failed"), (Total, "failed"))).Then(start =>
        {
            CaptureHarness.WriteRerun(start, (Adds, "passed"));
            _h.Time.Advance(TimeSpan.FromSeconds(61));
            return FakeChild.Exits(0);
        });

        CaptureRun run = _h.Run("--", "runner");

        Assert.Equal(2, _h.Processes.Starts.Count);
        Assert.Contains("\"reason\": \"timeCap\"", run.SummaryText, StringComparison.Ordinal);
    }

    [Fact]
    public void ANonCmdSafeBatchFileIsNeverStarted()
    {
        const string Odd = "Acme.Tests.CartTests.Total&Echo";
        _h.Lookup = (name, _) => ProgramLookupResult.Found(name + ".cmd");
        _h.Processes.Then(_h.FirstRun(1, (Odd, "failed")));

        CaptureRun run = _h.Run("--reruns", "1", "--", "runner");

        Assert.Single(_h.Processes.Starts);
        Assert.Equal("notCmdSafe", run.Summary["rerun"]!["attempts"]![0]!["invocations"]![0]!["state"]!.GetValue<string>());
        Assert.Equal(1, run.ExitCode);
    }

    [Fact]
    public void ARerunPhaseFailureKeepsTheExitCode()
    {
        _h.Processes.Then(_h.FirstRun(1, (Total, "failed"))).Then(_ => throw new InvalidOperationException("boom"));

        CaptureRun run = _h.Run("--", "runner");

        Assert.Equal(1, run.ExitCode);
        Assert.True(run.Has("capture failed while capturing the results"));
    }

    [Fact]
    public void ACancelDuringReRunsKeepsTheExitCode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows forwards nothing: Ctrl+C reaches the child from the console.");
        _h.Processes.Then(_h.FirstRun(1, (Total, "failed")))
            .Then(_ => FakeChild.Hangs(onTimedWait: () => _h.Signals.Raise(Signals.Terminate)));

        CaptureRun run = _h.Run("--", "runner");

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("cancelled", run.Summary["state"]!.GetValue<string>());
        Assert.Equal([Signals.Terminate], _h.Processes.Children[1].SignalsReceived);
        Assert.Equal(2, _h.Processes.Starts.Count);
        Assert.Contains("\"reason\": \"cancelled\"", run.SummaryText, StringComparison.Ordinal);
    }

    [Fact]
    public void ASignalBetweenInvocationsKeepsTheExitCode()
    {
        _h.Processes.Then(_h.FirstRun(1, (Adds, "failed"), (Total, "failed"))).Then(start =>
        {
            CaptureHarness.WriteRerun(start, (Adds, "passed"));
            _h.Signals.Raise(Signals.Terminate);
            return FakeChild.Exits(0);
        });

        CaptureRun run = _h.Run("--", "runner");

        Assert.Equal(1, run.ExitCode);
        Assert.Equal(2, _h.Processes.Starts.Count);
        Assert.Equal("cancelled", run.Summary["state"]!.GetValue<string>());
    }

    [Fact]
    public void ASignalAfterTheFirstRunKeepsItsResults()
    {
        _h.Processes.Then(_ =>
        {
            _h.Write("TestResults/results.xml", CaptureHarness.JUnit((Total, "failed")));

            // Disposed once the pipeline no longer tracks it: the signal reaches no child.
            return FakeChild.Exits(1, onDispose: () => _h.Signals.Raise(Signals.Terminate));
        });

        CaptureRun run = _h.Run("--", "runner");

        Assert.Equal(1, run.ExitCode);
        Assert.Empty(_h.Processes.Children[0].SignalsReceived);
        Assert.Single(_h.Processes.Starts);
        Assert.Equal("cancelled", run.Summary["state"]!.GetValue<string>());
        Assert.Single(run.Sessions());
        Assert.Contains("\"reason\": \"cancelled\"", run.SummaryText, StringComparison.Ordinal);
    }

    [Fact]
    public void ASignalWhileAChildStartsReachesIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows kills the tree instead.");
        _h.Processes.Then(_h.FirstRun(1, (Total, "failed"))).Then(_ =>
        {
            // Raised inside Start: before the pipeline tracks the child.
            _h.Signals.Raise(Signals.Terminate);
            return FakeChild.Hangs();
        });

        CaptureRun run = _h.Run("--", "runner");

        Assert.Equal(1, run.ExitCode);
        Assert.Equal([Signals.Terminate], _h.Processes.Children[1].SignalsReceived);
        Assert.Equal("cancelled", run.Summary["state"]!.GetValue<string>());
    }

    [Fact]
    public void ACancelDuringTheFirstRunWritesAnEmptyCancelledGroup()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows forwards nothing.");
        _h.Processes.Then(_ => FakeChild.Hangs(onWait: () => _h.Signals.Raise(Signals.Terminate)));

        CaptureRun run = _h.Run("--", "runner");

        Assert.Equal(128 + Signals.Terminate, run.ExitCode);
        Assert.Equal("cancelled", run.Summary["state"]!.GetValue<string>());
        Assert.Empty(run.Sessions());
    }

    [Fact]
    public void SignalsReachReRunChildren()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows forwards nothing.");
        _h.Processes.Then(_h.FirstRun(1, (Total, "failed")))
            .Then(_ => FakeChild.Hangs(onTimedWait: () => _h.Signals.Raise(Signals.Hangup)));

        _ = _h.Run("--", "runner");

        Assert.Equal([Signals.Hangup], _h.Processes.Children[1].SignalsReceived);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SigintIsNotForwardedInTheForeground(bool foreground)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix only.");
        _h.Signals.Foreground = foreground;
        FakeChild? first = null;
        _h.Processes.Then(_ => first = FakeChild.Hangs(onWait: () =>
        {
            _h.Signals.Raise(Signals.Interrupt);

            // In the foreground the terminal delivered Ctrl+C itself.
            first!.ExitNow(130);
        }));

        CaptureRun run = _h.Run("--", "runner");

        Assert.Equal(130, run.ExitCode);
        Assert.Equal(foreground ? [] : [Signals.Interrupt], first!.SignalsReceived);
        Assert.False(_h.Signals.Listening);
    }

    [Fact]
    public void AnInPlaceTemplateRestoresTheFirstRunsFiles()
    {
        using CaptureHarness h = new(CaptureHarness.InPlaceTemplate);
        h.Processes.Then(h.FirstRun(1, (Total, "failed"))).Then(CaptureHarness.Rerun((Total, "passed")));

        CaptureRun run = h.Run("--reruns", "1", "--", "runner");

        Assert.Contains("failure", h.Read("TestResults/results.xml"), StringComparison.Ordinal);
        Assert.Equal(2, run.Sessions().Length);
        Assert.Empty(Directory.GetDirectories(h.TempRoot));
    }

    [Fact]
    public void RestoringHappensWhenAReRunFails()
    {
        using CaptureHarness h = new(CaptureHarness.InPlaceTemplate);
        h.Processes.Then(h.FirstRun(1, (Total, "failed"))).Then(_ => throw new ChildStartException("no such file"));

        CaptureRun run = h.Run("--reruns", "1", "--", "runner");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("failure", h.Read("TestResults/results.xml"), StringComparison.Ordinal);
        Assert.Contains("\"reason\": \"notStarted\"", run.SummaryText, StringComparison.Ordinal);
    }

    [Fact]
    public void AFailedRestoreKeepsTheTempCopy()
    {
        using CaptureHarness h = new(CaptureHarness.InPlaceTemplate);
        h.Processes.Then(h.FirstRun(1, (Total, "failed"))).Then(_ =>
        {
            // Something takes the first run's path that can't be moved aside.
            Directory.CreateDirectory(Path.Combine(h.Root, "TestResults", "results.xml"));
            return FakeChild.Exits(0);
        });

        CaptureRun run = h.Run("--reruns", "1", "--", "runner");

        Assert.Equal(1, run.ExitCode);
        Assert.True(run.Has("capture failed while moving a result file"));
        string kept = Assert.Single(Directory.GetFiles(h.TempRoot, "results.xml", SearchOption.AllDirectories));
        Assert.Contains("first-run", kept, StringComparison.Ordinal);
    }

    [Fact]
    public void ACutInvocationsFilesAreMovedAside()
    {
        using CaptureHarness h = new(CaptureHarness.InPlaceTemplate);
        h.Processes.Then(h.FirstRun(1, (Total, "failed"))).Then(start => FakeChild.Hangs(onTimedWait: () =>
        {
            CaptureHarness.WriteRerun(start, (Total, "passed"));
            h.Time.Advance(TimeSpan.FromSeconds(120));
        }));

        CaptureRun run = h.Run("--reruns", "1", "--", "runner");

        Assert.Contains("failure", h.Read("TestResults/results.xml"), StringComparison.Ordinal);
        Assert.Single(run.Sessions());
        Assert.Contains("\"reason\": \"timeCap\"", run.SummaryText, StringComparison.Ordinal);
    }

    [Fact]
    public void OtherRunsGroupsArePrunedInCi()
    {
        _h.Context = Ci("4242", 1);
        PlaceGroup("20261101T000000Z-aaaaaaaa", "\"run\": { \"provider\": \"gitHub\", \"runId\": \"1\", \"runAttempt\": 1 },");
        PlaceGroup("20261101T000001Z-bbbbbbbb", "\"run\": { \"provider\": \"gitHub\", \"runId\": \"4242\", \"runAttempt\": 1 },");
        PlaceGroup("20261101T000002Z-cccccccc", "");
        Directory.CreateDirectory(Path.Combine(_h.CaptureFolder, "not-a-group"));
        _h.Processes.Then(_h.FirstRun(0, (Adds, "passed")));

        _ = _h.Run("--", "runner");

        string[] left = _h.Groups();
        Assert.DoesNotContain("20261101T000000Z-aaaaaaaa", left);
        Assert.Contains("20261101T000001Z-bbbbbbbb", left);
        Assert.Contains("20261101T000002Z-cccccccc", left);
        Assert.Contains("not-a-group", left);
    }

    [Fact]
    public void ThisRunsGroupsAreNeverPruned()
    {
        _h.Context = Ci("4242", 2);
        for (int i = 0; i < 12; i++)
            PlaceGroup($"20261101T0000{i:00}Z-aaaaaa{i:00}", "\"run\": { \"provider\": \"gitHub\", \"runId\": \"4242\", \"runAttempt\": 1 },");
        _h.Processes.Then(_h.FirstRun(0, (Adds, "passed")));

        _ = _h.Run("--", "runner");

        Assert.Equal(13, _h.Groups().Length);
    }

    [Fact]
    public void RunlessGroupsAreNotPrunedInCi()
    {
        _h.Context = Ci("4242", 1);
        for (int i = 0; i < 12; i++)
            PlaceGroup($"20261101T0000{i:00}Z-aaaaaa{i:00}", "");
        _h.Processes.Then(_h.FirstRun(0, (Adds, "passed")));

        _ = _h.Run("--", "runner");

        // The ten newest run-less ones stay, beside this run's own.
        Assert.Equal(11, _h.Groups().Length);
        Assert.DoesNotContain("20261101T000000Z-aaaaaa00", _h.Groups());
    }

    [Fact]
    public void LocallyTenGroupsAreKept()
    {
        for (int i = 0; i < 12; i++)
            PlaceGroup($"20261101T0000{i:00}Z-aaaaaa{i:00}", "\"run\": { \"provider\": \"gitHub\", \"runId\": \"1\", \"runAttempt\": 1 },");
        _h.Processes.Then(_h.FirstRun(0, (Adds, "passed")));

        _ = _h.Run("--", "runner");

        Assert.Equal(11, _h.Groups().Length);
        Assert.DoesNotContain("20261101T000000Z-aaaaaa00", _h.Groups());
        Assert.DoesNotContain("20261101T000001Z-aaaaaa01", _h.Groups());
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void AnUnlistableCaptureFolderStillGetsTheGroup()
    {
        if (OperatingSystem.IsWindows())
            Assert.Skip("Unix permissions.");

        // Entries can be made in it, but it can't be listed: pruning fails, writing doesn't.
        string folder = Directory.CreateDirectory(_h.CaptureFolder).FullName;
        File.SetUnixFileMode(folder, UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            _h.Processes.Then(_h.FirstRun(1, (Total, "failed"))).Then(CaptureHarness.Rerun((Total, "passed")));

            CaptureRun run = _h.Run("--reruns", "1", "--", "runner");

            Assert.Equal(1, run.ExitCode);
            Assert.Contains("capture failed while pruning old capture groups", run.Error, StringComparison.Ordinal);
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Assert.Equal(2, run.Sessions().Length);
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void ACommandThatNeverStartedWritesNoGroup()
    {
        _h.Lookup = (name, _) => ProgramLookupResult.NotFound(name, "not found on PATH");

        CaptureRun run = _h.Run("--", "runner");

        Assert.Equal(ExitCodes.CommandNotFound, run.ExitCode);
        Assert.Empty(_h.Groups());
        Assert.Empty(_h.Processes.Starts);
    }

    private static ProviderContext Ci(string runId, int attempt) => new()
    {
        Provider = SessionCiProvider.GitHub,
        Event = Xping.Core.Runs.RunEvent.Push,
        RunId = runId,
        RunAttempt = attempt,
    };

    private void PlaceGroup(string name, string run)
    {
        string summary = $$"""
            {
              "schemaVersion": "1.0",
              "captureId": "{{Guid.NewGuid()}}",
              "producer": { "name": "xping-capture", "version": "0.0.0" },
              "state": "complete",
              "startedAt": "2026-11-01T00:00:00Z",
              "endedAt": "2026-11-01T00:00:01Z",
              {{run}}
              "command": { "program": "runner", "exitCode": 0, "durationMs": 1 },
              "firstRun": { "files": 0, "sessions": [], "failedTests": 0 }
            }
            """;
        _h.Write(Path.Combine(".xping", "capture", name, "summary.json"), summary);
    }
}
