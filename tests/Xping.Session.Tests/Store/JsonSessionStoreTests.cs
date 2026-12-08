// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Logging.Abstractions;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;
using Xping.Session.Serialization;
using Xping.Session.Store;
using Xping.Session.Store.Internals;

namespace Xping.Session.Tests.Store;

// One test sets XPING_LOCAL_STORE, which is process-wide state.
[Collection("Sequential")]
public sealed class JsonSessionStoreTests : IDisposable
{
    private readonly string _root;

    public JsonSessionStoreTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "xping-session-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    // Tests that keep the default retention go through the public store; those that set options
    // construct the internal one.
    private LocalSessionStore OpenStore() => LocalSessionStore.Open(NullLogger.Instance, storePath: _root);

    private JsonSessionStore CreateStore(LocalStoreOptions? options = null) =>
        new(options ?? new LocalStoreOptions(), NullLogger.Instance, storePath: _root);

    private string SessionsDirectory => LocalStorePathResolver.GetSessionsDirectory(_root);

    private static TestExecution BuildExecution(
        string name,
        TestOutcome outcome = TestOutcome.Passed,
        string assembly = "MyApp.Tests")
    {
        TestIdentity identity = new TestIdentityBuilder()
            .WithFingerprint($"fingerprint-{name}")
            .WithFullyQualifiedName($"MyApp.Tests.SampleTests.{name}")
            .WithAssembly(assembly)
            .WithDisplayName(name)
            .WithSource("SampleTests.cs", 41)
            .Build();

        return new TestExecutionBuilder()
            .WithIdentity(identity)
            .WithOutcome(outcome)
            .WithAttempt(2, AttemptOrigin.FrameworkRetry, "RetryFact")
            .WithDuration(TimeSpan.FromMilliseconds(1234))
            .WithStartedAt(new DateTime(2026, 8, 1, 9, 0, 0, DateTimeKind.Utc))
            .WithException(
                "System.InvalidOperationException",
                "Expected 3 but found 4",
                "   at MyApp.Tests.SampleTests.Failing()")
            .Build();
    }

    private static TestSession BuildSession(
        DateTime startedAt,
        string assembly = "MyApp.Tests",
        int testCount = 2)
    {
        var executions = Enumerable
            .Range(0, testCount)
            .Select(i => BuildExecution($"Test{i}", assembly: assembly))
            .ToList();

        return new TestSessionBuilder()
            .WithSessionId(Guid.NewGuid())
            .WithStartedAt(startedAt)
            .WithEndedAt(startedAt.AddMinutes(1))
            .WithRun(new RunContext
            {
                Provider = CiProvider.GitHub,
                CommitSha = "a3f9c2e1d0b7a4f18e6c5d3b2a190f8e7d6c5b4a",
                Branch = "main",
            })
            .WithEnvironment(new SessionEnvironment { Key = "linux-x64/test", KeySource = EnvironmentKeySource.Auto })
            .AddExecutions(executions)
            .Build();
    }

    /// <summary>
    /// Builds one session recording several test assemblies, as a shared test host produces.
    /// </summary>
    private static TestSession BuildMixedSession(
        DateTime startedAt, params (string Assembly, int TestCount)[] assemblies)
    {
        var executions = new List<TestExecution>();

        foreach ((string assembly, int count) in assemblies)
        {
            for (int i = 0; i < count; i++)
                executions.Add(BuildExecution($"{assembly}Test{i}", assembly: assembly));
        }

        return new TestSessionBuilder()
            .WithSessionId(Guid.NewGuid())
            .WithStartedAt(startedAt)
            .WithEndedAt(startedAt.AddMinutes(1))
            .AddExecutions(executions)
            .Build();
    }

    [Fact]
    public void ARelativeStorePathIsReadFromTheRepositoryRoot()
    {
        // Used as given, a relative path landed under the test host's current directory, the test
        // project's output folder, while the CLI looked under its own.
        string repo = Path.Combine(_root, "repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        string bin = Path.Combine(repo, "tests", "MyTests", "bin", "Release", "net10.0");
        Directory.CreateDirectory(bin);

        var store = LocalSessionStore.Open(NullLogger.Instance, startDirectory: bin, storePath: ".xping-ci");

        Assert.Equal(Path.Combine(repo, ".xping-ci"), store.StorePath);
    }

    [Fact]
    public void ASessionLandsInTheRepositoryStoreWhenXpingLocalStoreIsSetAfterTheStoreIsBuilt()
    {
        // The SDK builds its store at Initialize but resolves the root on the first write, at the
        // end of the run. A test that points a tool at a fixture store in between must not take
        // the run's own session with it.
        string repo = Path.Combine(_root, "repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        string fixture = Path.Combine(_root, "fixture");
        var store = LocalSessionStore.Open(NullLogger.Instance, startDirectory: repo);

        System.Environment.SetEnvironmentVariable(LocalSessionStore.StoreVariable, fixture);
        try
        {
            Assert.True(store.Write(BuildSession(new DateTime(2026, 8, 1, 9, 0, 0, DateTimeKind.Utc))));
        }
        finally
        {
            System.Environment.SetEnvironmentVariable(LocalSessionStore.StoreVariable, null);
        }

        Assert.Single(Directory.GetFiles(
            LocalStorePathResolver.GetSessionsDirectory(Path.Combine(repo, LocalStorePathResolver.StoreDirectoryName))));
        Assert.False(Directory.Exists(fixture));
    }

    [Fact]
    public void AWrittenSessionReadsBackWhole()
    {
        LocalSessionStore store = OpenStore();
        TestSession written = BuildSession(new DateTime(2026, 8, 1, 9, 0, 0, DateTimeKind.Utc));

        Assert.True(store.Write(written));

        TestSession read = Assert.Single(StoredSessions.Read(store));

        Assert.Equal(written.SessionId, read.SessionId);
        Assert.Equal(written.StartedAt, read.StartedAt);
        Assert.Equal(written.Executions.Count, read.Executions.Count);

        // Everything survives: the stored session is the written one.
        Assert.Equal(SessionDocument.Write(written), SessionDocument.Write(read));
    }

    [Fact]
    public void RetentionPrunesOldestFirstAndNeverTheNewest()
    {
        JsonSessionStore store = CreateStore(new LocalStoreOptions { MaxRuns = 3 });
        var baseTime = new DateTime(2026, 8, 1, 9, 0, 0, DateTimeKind.Utc);

        for (int i = 0; i < 6; i++)
            store.Write(BuildSession(baseTime.AddMinutes(i)));

        IReadOnlyList<TestSession> sessions = StoredSessions.Read(store);

        Assert.Equal(3, sessions.Count);
        Assert.Equal(baseTime.AddMinutes(5), sessions[0].StartedAt);
        Assert.Equal(baseTime.AddMinutes(3), sessions[2].StartedAt);
    }

    [Fact]
    public void RetentionKeepsTheNewestEvenWhenItAloneExceedsTheSizeLimit()
    {
        JsonSessionStore store = CreateStore(new LocalStoreOptions { MaxBytes = 1 });

        store.Write(BuildSession(new DateTime(2026, 8, 1, 9, 0, 0, DateTimeKind.Utc)));
        store.Write(BuildSession(new DateTime(2026, 8, 1, 9, 1, 0, DateTimeKind.Utc)));

        Assert.Single(StoredSessions.Read(store));
    }

    [Fact]
    public void RetentionCountsRunsPerAssembly()
    {
        // Three test projects sharing one store must each keep their own history: a store-wide count
        // of 50 would leave each with a third of it.
        LocalSessionStore store = OpenStore();
        var baseTime = DateTime.UtcNow.AddHours(-6);
        string[] assemblies = ["Alpha.Tests", "Beta.Tests", "Gamma.Tests"];

        for (int i = 0; i < 40; i++)
        {
            foreach (string assembly in assemblies)
                store.Write(BuildSession(baseTime.AddMinutes(i), assembly: assembly));
        }

        Assert.Equal(120, StoredSessions.Read(store).Count);
        foreach (string assembly in assemblies)
            Assert.Equal(40, StoredSessions.Read(store, assembly).Count);
    }

    [Fact]
    public void RetentionPrunesTheBusiestAssemblyWithoutTouchingTheOthers()
    {
        JsonSessionStore store = CreateStore(new LocalStoreOptions { MaxRuns = 3 });
        var baseTime = DateTime.UtcNow.AddHours(-6);

        store.Write(BuildSession(baseTime, assembly: "Beta.Tests"));
        store.Write(BuildSession(baseTime.AddMinutes(1), assembly: "Beta.Tests"));

        for (int i = 0; i < 6; i++)
            store.Write(BuildSession(baseTime.AddMinutes(2 + i), assembly: "Alpha.Tests"));

        IReadOnlyList<TestSession> alpha = StoredSessions.Read(store, "Alpha.Tests");
        Assert.Equal(3, alpha.Count);
        Assert.Equal(baseTime.AddMinutes(5), alpha[2].StartedAt);
        Assert.Equal(2, StoredSessions.Read(store, "Beta.Tests").Count);
    }

    [Fact]
    public void RetentionKeepsAMixedRunWhileAnyOfItsAssembliesStillNeedsIt()
    {
        JsonSessionStore store = CreateStore(new LocalStoreOptions { MaxRuns = 2 });
        var baseTime = DateTime.UtcNow.AddHours(-6);

        store.Write(BuildMixedSession(baseTime, ("Alpha.Tests", 1), ("Beta.Tests", 1)));

        // Alpha moves past the mixed run; Beta has run nothing since, so it is still Beta's history.
        for (int i = 1; i <= 4; i++)
            store.Write(BuildSession(baseTime.AddMinutes(i), assembly: "Alpha.Tests"));

        Assert.Single(StoredSessions.Read(store, "Beta.Tests"));
        Assert.Equal(3, StoredSessions.Read(store, "Alpha.Tests").Count);

        // Once Beta has two newer runs of its own, nothing needs the mixed run any more.
        store.Write(BuildSession(baseTime.AddMinutes(5), assembly: "Beta.Tests"));
        store.Write(BuildSession(baseTime.AddMinutes(6), assembly: "Beta.Tests"));

        Assert.Equal(2, StoredSessions.Read(store, "Beta.Tests").Count);
        Assert.Equal(2, StoredSessions.Read(store, "Alpha.Tests").Count);
    }

    [Fact]
    public void RetentionDeletesRunsOlderThanTheAgeLimit()
    {
        JsonSessionStore store = CreateStore(new LocalStoreOptions { MaxAge = TimeSpan.FromDays(1) });

        store.Write(BuildSession(DateTime.UtcNow.AddHours(-2)));
        string first = Assert.Single(Directory.GetFiles(SessionsDirectory));
        File.SetLastWriteTimeUtc(first, DateTime.UtcNow.AddDays(-2));

        store.Write(BuildSession(DateTime.UtcNow.AddHours(-1)));

        Assert.Single(StoredSessions.Read(store));
        Assert.False(File.Exists(first));
    }

    [Fact]
    public void RetentionDeletesATempFileAKilledWriteLeftBehind()
    {
        LocalSessionStore store = OpenStore();

        store.Write(BuildSession(DateTime.UtcNow.AddHours(-2)));
        string orphan = Assert.Single(Directory.GetFiles(SessionsDirectory)) + ".tmp";
        File.WriteAllText(orphan, "leftover from a killed process");
        File.SetLastWriteTimeUtc(orphan, DateTime.UtcNow - StoreRetention.OrphanedTempAge - TimeSpan.FromMinutes(1));

        store.Write(BuildSession(DateTime.UtcNow.AddHours(-1)));

        Assert.False(File.Exists(orphan));
        Assert.Equal(2, StoredSessions.Read(store).Count);
    }

    [Fact]
    public void AWriteThatFailsRemovesItsTempFile()
    {
        LocalSessionStore store = OpenStore();
        TestSession session = BuildSession(DateTime.UtcNow.AddHours(-1));
        store.Write(BuildSession(DateTime.UtcNow.AddHours(-2)));

        // A directory where the session file should go makes the move into place fail.
        string path = Path.Combine(
            SessionsDirectory, SessionFileName.For(session, DateTime.UtcNow));
        Directory.CreateDirectory(path);

        Assert.False(store.Write(session));
        Assert.Empty(Directory.GetFiles(SessionsDirectory, SessionFileName.TempSearchPattern));
    }

    [Fact]
    public void AnUndatedSessionIsNotTheFirstRunRetentionRemoves()
    {
        // Importers leave startedAt absent when the input doesn't say. Named at tick 0, such a run
        // would be the oldest file and pruned the moment it was written.
        JsonSessionStore store = CreateStore(new LocalStoreOptions { MaxRuns = 3 });
        var baseTime = DateTime.UtcNow.AddHours(-3);

        for (int i = 0; i < 3; i++)
            store.Write(BuildSession(baseTime.AddMinutes(i)));

        Assert.True(store.Write(BuildSession(baseTime) with { StartedAt = null, EndedAt = null }));

        IReadOnlyList<TestSession> sessions = StoredSessions.Read(store);
        Assert.Equal(3, sessions.Count);
        Assert.Contains(sessions, s => s.StartedAt is null);
    }

    [Fact]
    public void RetentionLeavesATempFileThatMayStillBeAnotherHostsWriteInProgress()
    {
        LocalSessionStore store = OpenStore();

        store.Write(BuildSession(DateTime.UtcNow.AddHours(-2)));
        string pending = Assert.Single(Directory.GetFiles(SessionsDirectory)) + ".tmp";
        File.WriteAllText(pending, "another host is still writing this");

        store.Write(BuildSession(DateTime.UtcNow.AddHours(-1)));

        Assert.True(File.Exists(pending));
    }

    [Fact]
    public void RetentionCountsATempFileStillOnDiskTowardTheSizeLimit()
    {
        var baseTime = DateTime.UtcNow.AddHours(-3);
        JsonSessionStore unbounded = CreateStore();
        unbounded.Write(BuildSession(baseTime));
        unbounded.Write(BuildSession(baseTime.AddMinutes(1)));

        FileInfo[] files = new DirectoryInfo(SessionsDirectory).GetFiles();
        long largest = files.Max(f => f.Length);

        // Room for a third run, but not for a third run and the temp file; deleting one run makes
        // room again. The half-run margins absorb the few bytes compressed sizes differ by.
        JsonSessionStore bounded = CreateStore(new LocalStoreOptions { MaxBytes = files.Sum(f => f.Length) + (2 * largest) });
        string pending = files[0].FullName + ".tmp";
        File.WriteAllBytes(pending, new byte[largest + (largest / 2)]);

        bounded.Write(BuildSession(baseTime.AddMinutes(2)));

        Assert.Equal(2, StoredSessions.Read(bounded).Count);
        Assert.True(File.Exists(pending));
    }

    [Fact]
    public void RetentionBySizeSparesEveryAssemblysNewestRunsFirst()
    {
        // Beta's runs are the oldest in the store. Oldest-first size pruning would delete them all
        // for Alpha's sake; Alpha's runs beyond its own spared ones have to go first.
        var baseTime = DateTime.UtcNow.AddHours(-6);
        JsonSessionStore unbounded = CreateStore();

        for (int i = 0; i < StoreRetention.SparedRunsPerAssembly; i++)
            unbounded.Write(BuildSession(baseTime.AddMinutes(i), assembly: "Beta.Tests"));

        for (int i = 0; i < 30; i++)
            unbounded.Write(BuildSession(baseTime.AddMinutes(100 + i), assembly: "Alpha.Tests"));

        FileInfo[] files = new DirectoryInfo(SessionsDirectory).GetFiles();
        long total = files.Sum(f => f.Length);
        long largest = files.Max(f => f.Length);

        JsonSessionStore bounded = CreateStore(new LocalStoreOptions { MaxBytes = total - (5 * largest) });
        bounded.Write(BuildSession(baseTime.AddMinutes(200), assembly: "Alpha.Tests"));

        Assert.Equal(StoreRetention.SparedRunsPerAssembly, StoredSessions.Read(bounded, "Beta.Tests").Count);

        int alpha = StoredSessions.Read(bounded, "Alpha.Tests").Count;
        Assert.InRange(alpha, StoreRetention.SparedRunsPerAssembly, 25);
    }

    [Fact]
    public void RetentionCountsAnUntaggedWideRunUnderEveryAssemblyItCovers()
    {
        // Too many assemblies to tag in its name, so retention reads them from the file.
        JsonSessionStore store = CreateStore(new LocalStoreOptions { MaxRuns = 1 });
        var baseTime = DateTime.UtcNow.AddHours(-6);
        var wide = Enumerable.Range(0, 9).Select(i => ($"Wide{i}.Tests", 1)).ToArray();

        store.Write(BuildMixedSession(baseTime, wide));
        Assert.Null(SessionFileName.ParseTags(Path.GetFileName(Directory.GetFiles(SessionsDirectory).Single())));

        // Wide0 moves on; the other eight still need the wide run.
        store.Write(BuildSession(baseTime.AddMinutes(1), assembly: "Wide0.Tests"));
        Assert.Single(StoredSessions.Read(store, "Wide8.Tests"));

        // A second wide run replaces the first for all nine.
        store.Write(BuildMixedSession(baseTime.AddMinutes(2), wide));
        Assert.Equal(baseTime.AddMinutes(2), Assert.Single(StoredSessions.Read(store, "Wide8.Tests")).StartedAt);
    }

    [Fact]
    public void WriteNamesTheFileAfterTheAssembliesItsExecutionsCover()
    {
        LocalSessionStore store = OpenStore();

        store.Write(BuildMixedSession(
            new DateTime(2026, 8, 1, 9, 0, 0, DateTimeKind.Utc), ("Beta.Tests", 1), ("Alpha.Tests", 1)));

        string file = Directory.GetFiles(SessionsDirectory).Single();
        Assert.Equal(
            [SessionFileName.Tag("Alpha.Tests"), SessionFileName.Tag("Beta.Tests")],
            SessionFileName.ParseTags(Path.GetFileName(file)));
    }

    [Fact]
    public void RetentionOnAnEmptyDirectoryDoesNothing()
    {
        Directory.CreateDirectory(SessionsDirectory);

        StoreRetention.Apply(SessionsDirectory, new LocalStoreOptions(), _ => [], NullLogger.Instance);

        Assert.Empty(Directory.GetFiles(SessionsDirectory));
    }
}
