// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Runtime.InteropServices;
using Xping.Core.Diagnostics;
using Xping.Evidence.Sessions;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using Xping.Session.Store.Internals;

namespace Xping.Evidence.Tests.Sessions;

/// <summary>Selecting the current run from a store (Spec 022 §7, §13 Selection).</summary>
public sealed class SessionStoreReaderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("xping-stores-").FullName;
    private readonly List<string> _opened = [];

    public void Dispose()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && Directory.Exists(Sessions))
            File.SetUnixFileMode(Sessions, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        Directory.Delete(_root, recursive: true);
    }

    public static TheoryData<string> Cases() => [.. StoreCases.Names()];

    private string Sessions => Path.Combine(_root, "sessions");

    // Reads as the importer does, and records which files were opened.
    private SessionStoreReader Reader => new((path, ct) =>
    {
        _opened.Add(Path.GetFileName(path));
        return SessionImporter.ReadAsync(path, ct);
    });

    private async Task<StoreSelection> SelectAsync(string name)
    {
        StoreCases.Write(name, Sessions);
        return await Reader.SelectAsync(Sessions, StoreCases.Context(name), TestContext.Current.CancellationToken);
    }

    private static string[] Ids(StoreSelection selection) =>
        [.. selection.Sessions.Select(s => s.SessionId.ToString()[..8])];

    private void AddFile(DateTime nameTime, string source)
    {
        string name = SessionFileName.Build(nameTime, Guid.NewGuid(), []);
        File.WriteAllBytes(Path.Combine(Sessions, name), SessionSamples.Gzip(File.ReadAllBytes(source)));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task EveryStoreCaseSelectsItsExpectedSessions(string name)
    {
        StoreSelection selection = await SelectAsync(name);

        Assert.Equal(StoreCases.DescribeExpected(name), StoreCases.Describe(selection, Sessions));
        Assert.Equal(selection.Sessions.Count, selection.Files.Count);
    }

    // A fixture named at another time than its session would test a store the SDK never writes.
    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryStoreFileIsNamedForItsSession(string name)
    {
        foreach ((string fileName, string source) in StoreCases.Write(name, Path.Combine(_root, name)))
        {
            if (SessionFileName.TryParseStartedAt(fileName, out DateTime nameTime) && StoreCases.NameTimeOf(source) is { } expected)
                Assert.Equal(expected, nameTime);
        }
    }

    // --- Local mode (§7.2) ---

    [Fact]
    public async Task ASolutionRunIsReadWhole() =>
        Assert.Equal(["00220103", "00220102", "00220101"], Ids(await SelectAsync("solution-run")));

    [Fact]
    public async Task ProjectsRunOneAfterAnotherAreOneRun() =>
        Assert.Equal(3, (await SelectAsync("sequential-projects")).Sessions.Count);

    [Fact]
    public async Task AGapEndsTheRun() =>
        Assert.Equal(["00220304", "00220303"], Ids(await SelectAsync("gap-ends-run")));

    [Fact]
    public async Task AReRunReadsOnlyTheNewerSessionOfItsProject()
    {
        StoreSelection selection = await SelectAsync("rerun-one-project");

        // The re-run of Shop.Api.Tests chains with the run before it; its older session gives way.
        Assert.Equal(["00220404", "00220403", "00220401"], Ids(selection));
        Assert.Equal(TestOutcome.Passed, selection.Sessions[0].Executions[0].Outcome);
    }

    [Fact]
    public async Task TwoTargetsOfOneProjectAreBothRead() =>
        Assert.Equal(["00220502", "00220501"], Ids(await SelectAsync("two-targets")));

    [Fact]
    public async Task ExecutionsWithoutAnAssemblyAreNeverDeduplicated() =>
        Assert.Equal(["00220602", "00220601"], Ids(await SelectAsync("no-assembly")));

    [Fact]
    public async Task ALongProjectThatOverlapsTheAnchorJoinsWhateverTheReadingOrder() =>
        Assert.Equal(["00221003", "00221002", "00221001"], Ids(await SelectAsync("long-project")));

    [Fact]
    public async Task AnEmptySessionNeitherStartsNorBreaksARun()
    {
        StoreSelection selection = await SelectAsync("empty-newest");

        Assert.Equal(["00220702", "00220701"], Ids(selection));
        Assert.Empty(selection.Diagnostics);
    }

    [Fact]
    public async Task AnUnreadableStoreFileIsXPD033AndTheRestIsRead()
    {
        StoreSelection selection = await SelectAsync("unreadable-in-run");

        Assert.Equal(["00220802", "00220801"], Ids(selection));
        Diagnostic diagnostic = Assert.Single(selection.Diagnostics);
        Assert.Equal(DiagnosticCodes.StoredSessionUnreadable, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.StartsWith("A stored session was skipped: The file can't be read:", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUndatedSessionIsPlacedByItsNameTime() =>
        Assert.Equal(["00220902", "00220901"], Ids(await SelectAsync("undated")));

    [Fact]
    public async Task AnUnparsableFileNameIsXPD033()
    {
        StoreSelection selection = await SelectAsync("unparsable-name");

        Assert.Equal(["00221101"], Ids(selection));
        Assert.Equal("session-backup.json.gz", Path.GetFileName(Assert.Single(selection.Diagnostics).File));
        Assert.DoesNotContain("session-backup.json.gz", _opened);
    }

    [Fact]
    public async Task OlderFilesAreNotOpened()
    {
        StoreCases.Write("gap-ends-run", Sessions);
        string old = SessionSamples.PathOf("stores", "gap-ends-run", "old-a.json");
        AddFile(new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc), old);
        AddFile(new DateTime(2026, 11, 10, 10, 0, 0, DateTimeKind.Utc), old);

        StoreSelection selection = await Reader.SelectAsync(Sessions, StoreCases.Context("gap-ends-run"), TestContext.Current.CancellationToken);

        Assert.Equal(["00220304", "00220303"], Ids(selection));
        Assert.Equal(4, _opened.Count);
    }

    [Fact]
    public async Task FilesTooOldToJoinAreNotOpened()
    {
        StoreCases.Write("solution-run", Sessions);
        string empty = SessionSamples.PathOf("stores", "empty-newest", "empty.json");

        // The run's floor is 10:00:00; a file can reach it only when named at most 2 minutes and
        // 24 hours before.
        DateTime cutoff = new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc) - TimeSpan.FromMinutes(2) - TimeSpan.FromHours(24);
        AddFile(cutoff, empty);
        AddFile(cutoff - TimeSpan.FromSeconds(1), empty);

        StoreSelection selection = await Reader.SelectAsync(Sessions, StoreCases.Context("solution-run"), TestContext.Current.CancellationToken);

        Assert.Equal(3, selection.Sessions.Count);
        Assert.Equal(4, _opened.Count);
    }

    [Fact]
    public async Task AMissingSessionsDirectoryIsAnEmptySelection()
    {
        StoreSelection selection = await Reader.SelectAsync(Sessions, StoreCases.Context("empty-store"), TestContext.Current.CancellationToken);

        Assert.Empty(selection.Sessions);
        Assert.Empty(selection.Diagnostics);
    }

    [Fact]
    public async Task AnUnlistableDirectoryIsXPD033()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return; // No chmod; access control lists are not worth a Windows-only setup here.

        StoreCases.Write("solution-run", Sessions);
        File.SetUnixFileMode(Sessions, UnixFileMode.None);

        StoreSelection selection = await Reader.SelectAsync(Sessions, StoreCases.Context("solution-run"), TestContext.Current.CancellationToken);

        Assert.Empty(selection.Sessions);
        Diagnostic diagnostic = Assert.Single(selection.Diagnostics);
        Assert.Equal(DiagnosticCodes.StoredSessionUnreadable, diagnostic.Code);
        Assert.Equal(Sessions, diagnostic.File);
        Assert.Contains("can't be listed", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("The rest of the store is read", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEmptySessionsDirectoryUnderXpingIsAnEmptyStore()
    {
        string sessions = Directory.CreateDirectory(Path.Combine(_root, ".xping", "sessions")).FullName;

        Assert.True(SessionStores.TryGetSessionsDirectory(Path.Combine(_root, ".xping"), out string? found));
        Assert.Equal(sessions, found);

        StoreSelection selection = await Reader.SelectAsync(found, StoreCases.Context("empty-store"), TestContext.Current.CancellationToken);
        Assert.Empty(selection.Sessions);
        Assert.Empty(selection.Diagnostics);
    }

    [Fact]
    public async Task SelectedSessionsAreStampedAndKeyedByNameGiveXPD005()
    {
        Directory.CreateDirectory(Sessions);
        AddFile(new DateTime(2026, 11, 30, 10, 5, 0, DateTimeKind.Utc), SessionSamples.InputOf("keys"));

        StoreSelection selection = await Reader.SelectAsync(Sessions, StoreCases.Context("empty-store"), TestContext.Current.CancellationToken);

        TestSession session = Assert.Single(selection.Sessions);
        // Stamped outside CI: the SDK's own environment is kept, not replaced by the context's.
        Assert.NotEqual(StoreCases.Context("empty-store").Environment.Key, session.Environment?.Key);
        Assert.Equal("macos-arm64", session.Environment?.Key);
        Diagnostic diagnostic = Assert.Single(selection.Diagnostics);
        Assert.Equal(DiagnosticCodes.TestsWithoutFingerprint, diagnostic.Code);
        Assert.Equal(Assert.Single(selection.Files), diagnostic.File);
    }

    // --- CI mode (§7.1) ---

    [Fact]
    public async Task OnlyThisRunsSessionsAreSelected()
    {
        StoreSelection selection = await SelectAsync("ci-another-run");

        Assert.Equal(["00221301"], Ids(selection));
        Assert.Contains("1 another run", Assert.Single(selection.Diagnostics).Message, StringComparison.Ordinal);
    }

    // Stamping puts the context's run on every session; read after it, the other run's session
    // would look like this run's.
    [Fact]
    public async Task SelectionReadsTheFilesRunBeforeStamping()
    {
        StoreSelection selection = await SelectAsync("ci-another-run");

        Assert.DoesNotContain(selection.Sessions, s => s.SessionId.ToString().StartsWith("00221302", StringComparison.Ordinal));
        Assert.All(selection.Sessions, s => Assert.Equal("1001", s.Run!.RunId));
    }

    [Fact]
    public async Task OtherJobsOfTheRunAreSelected()
    {
        StoreSelection selection = await SelectAsync("ci-other-job");

        // Not by time: the other job ran half an hour before.
        Assert.Equal(["00221401", "00221402"], Ids(selection));
        Assert.Equal("linux-x64/integration", selection.Sessions[1].Environment!.Key);
    }

    [Fact]
    public async Task AReRunLegsEarlierAttemptIsSuperseded()
    {
        StoreSelection selection = await SelectAsync("ci-rerun-one-leg");

        Assert.DoesNotContain("00221501", Ids(selection));
        Assert.Contains("1 superseded by a newer attempt", Assert.Single(selection.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LegsThatWerentReRunKeepTheirFirstAttempt() =>
        Assert.Contains("00221502", Ids(await SelectAsync("ci-rerun-one-leg")));

    [Fact]
    public async Task ALegSharingTheKeyIsNotSupersededUnlessCovered() =>
        Assert.Contains("00221503", Ids(await SelectAsync("ci-rerun-one-leg")));

    [Fact]
    public async Task TheFilesAttemptIsKeptWhenStampedOnlyForThisRun()
    {
        StoreSelection selection = await SelectAsync("ci-rerun-one-leg");

        Assert.Equal([2, 1, 1], selection.Sessions.Select(s => s.Run!.RunAttempt ?? 0));
    }

    [Fact]
    public async Task ALaterAttemptIsNotSelected()
    {
        StoreSelection selection = await SelectAsync("ci-later-attempt");

        Assert.Equal(["00221601"], Ids(selection));
        Assert.Contains("1 a later attempt", Assert.Single(selection.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NotSelectedSessionsGiveOneXPD034()
    {
        StoreSelection selection = await SelectAsync("ci-later-attempt");

        Diagnostic diagnostic = Assert.Single(selection.Diagnostics);
        Assert.Equal(DiagnosticCodes.StoredSessionsNotSelected, diagnostic.Code);
        Assert.Equal(Sessions, diagnostic.File);
        Assert.StartsWith("2 stored sessions were not read as this run's: 1 another run, 1 a later attempt.", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("--results", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAttemptOnOneSideOnlyIsNoMatch()
    {
        StoreSelection selection = await SelectAsync("ci-attempt-not-recorded");

        Assert.Empty(selection.Sessions);
        Assert.Contains("1 attempt not recorded", Assert.Single(selection.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASessionWithoutARunIsNotSelectedInCI()
    {
        StoreSelection selection = await SelectAsync("ci-mixed");

        Assert.Equal(["00221801"], Ids(selection));
        Assert.Contains("1 no run recorded", Assert.Single(selection.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunlessSessionsAreReadByTimeOnlyWhenNothingMatches()
    {
        StoreSelection selection = await SelectAsync("ci-runless-only");

        // The older run-less session is a run of its own, 10 minutes before.
        Assert.Equal(["00221703", "00221702"], Ids(selection));
        Diagnostic diagnostic = Assert.Single(selection.Diagnostics);
        Assert.Equal(DiagnosticCodes.StoredSessionsSelectedByTime, diagnostic.Code);
        Assert.Contains("the latest 2 sessions", diagnostic.Message, StringComparison.Ordinal);

        // Stamped with this run, as any session read in CI.
        Assert.All(selection.Sessions, s => Assert.Equal("1001", s.Run!.RunId));
    }

    [Fact]
    public async Task ARerunNeverReadsRunlessSessions()
    {
        StoreCases.Write("ci-runless-only", Sessions);
        ImportContext rerun = StoreCases.Context("ci-runless-only") is var context
            ? context with { Run = context.Run! with { RunAttempt = 2 } }
            : null!;

        StoreSelection selection = await Reader.SelectAsync(Sessions, rerun, TestContext.Current.CancellationToken);

        Assert.Empty(selection.Sessions);
        Assert.Contains("3 no run recorded", Assert.Single(selection.Diagnostics).Message, StringComparison.Ordinal);
    }
}
