// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;
using Xping.Testing;

namespace Xping.Evidence.Tests;

public sealed class ImporterContractTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("xping-evidence-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static ImportContext Context(
        string? runId = "42",
        int? runAttempt = 2,
        JobIdentity? job = null,
        RunnerClass? runnerClass = null,
        string key = "ignored",
        EnvironmentKeySource keySource = EnvironmentKeySource.Auto) =>
        new(
            runId is null ? null : new RunContext { Provider = CiProvider.GitHub, RunId = runId, RunAttempt = runAttempt, CommitSha = "abc123" },
            new SessionEnvironment
            {
                Key = key,
                KeySource = keySource,
                RunnerClass = runnerClass ?? new RunnerClass { Os = RunnerOs.Linux, Arch = RunnerArch.X64 },
                Job = job ?? new JobIdentity { Name = "test" },
            },
            RepositoryRoot: null,
            TimeProvider.System);

    private string Write(string name, string content)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static Task<ImportResult> Import(IEvidenceImporter importer, string path, ImportContext context) =>
        importer.ImportAsync(path, context, TestContext.Current.CancellationToken);

    [Fact]
    public async Task AnImporterStampsTheContextsRunAndEnvironment()
    {
        ImportContext context = Context();

        ImportResult result = await Import(new FakeLineImporter(), Write("a.lines", "Shop.Tests.A passed\n"), context);

        TestSession session = Assert.Single(result.Sessions);
        Assert.Equal(context.Run, session.Run);
        Assert.Equal("linux-x64/test", session.Environment!.Key);
        Assert.Equal(EnvironmentKeySource.Auto, session.Environment.KeySource);
        Assert.Null(session.StartedAt);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void AFileValueFillsOnlyWhatTheContextLacks()
    {
        RunContext file = new()
        {
            Provider = CiProvider.GitHub,
            Repository = "acme/shop",
            RunId = "1",
            Branch = "feature",
            PullRequest = new PullRequestInfo { Number = 7, HeadBranch = "feature" },
        };
        RunContext context = new()
        {
            Provider = CiProvider.GitHub,
            RunId = "42",
            PullRequest = new PullRequestInfo { Number = 7, BaseBranch = "main" },
        };

        Assert.Equal(
            new RunContext
            {
                Provider = CiProvider.GitHub,
                Repository = "acme/shop",
                RunId = "42",
                Branch = "feature",
                PullRequest = new PullRequestInfo { Number = 7, BaseBranch = "main", HeadBranch = "feature" },
            },
            SessionStamping.Merge(context, file));

        SessionEnvironment merged = SessionStamping.Merge(
            Context(job: new JobIdentity { Name = "test" }).Environment,
            new SessionEnvironment
            {
                Key = "file-key",
                KeySource = EnvironmentKeySource.Auto,
                RunnerClass = new RunnerClass { Os = RunnerOs.Windows, Image = "win22" },
                Job = new JobIdentity { Name = "other", MatrixLeg = "net8.0" },
                Runner = new RunnerInfo { CpuCount = 4 },
            });

        Assert.Equal(RunnerOs.Linux, merged.RunnerClass!.Os);
        Assert.Equal("win22", merged.RunnerClass.Image);
        Assert.Equal(new JobIdentity { Name = "test", MatrixLeg = "net8.0" }, merged.Job);
        Assert.Equal(4, merged.Runner!.CpuCount);
        Assert.Equal("linux-x64/test[net8.0]", merged.Key);
    }

    [Fact]
    public void ALocalRunKeepsTheFilesRun()
    {
        var file = new RunContext { Provider = CiProvider.GitLab, RunId = "9" };

        Assert.Same(file, SessionStamping.Merge(null, file));
    }

    [Fact]
    public async Task ImportingTheSameFileTwiceGivesTheSameSessionId()
    {
        string path = Write("a.lines", "Shop.Tests.A passed\n");

        ImportResult first = await Import(new FakeLineImporter(), path, Context());
        ImportResult second = await Import(new FakeLineImporter(), path, Context());

        Assert.Equal(first.Sessions[0].SessionId, second.Sessions[0].SessionId);
    }

    [Fact]
    public async Task IdenticalFilesFromTwoMatrixLegsGetDifferentSessionIds()
    {
        string a = Write("a.lines", "Shop.Tests.A passed\n");
        string b = Write("b.lines", "Shop.Tests.A passed\n");

        Guid legA = (await Import(new FakeLineImporter(), a, Context(job: new JobIdentity { Name = "test", MatrixLeg = "1" }))).Sessions[0].SessionId;
        Guid legB = (await Import(new FakeLineImporter(), b, Context(job: new JobIdentity { Name = "test", MatrixLeg = "2" }))).Sessions[0].SessionId;
        Guid rerun = (await Import(new FakeLineImporter(), a, Context(runAttempt: 3, job: new JobIdentity { Name = "test", MatrixLeg = "1" }))).Sessions[0].SessionId;

        Assert.Equal(3, new[] { legA, legB, rerun }.Distinct().Count());
    }

    [Fact]
    public void TheSessionIdIsAUuidV5InTheXpingNamespace()
    {
        // Computed with Python's uuid.uuid5 over the name §7 defines.
        ImportContext context = Context(key: "linux-x64/test");

        Assert.Equal(new Guid("8b3f462c-7f7d-5574-96e4-62295902111b"), SessionIds.Version5(SessionIds.Namespace, "hello"));
        Assert.Equal(
            new Guid("940345f5-464f-5dcc-9d60-d16ae89e381a"),
            SessionIds.Derive("Shop.Tests.A passed\n"u8, 0, context));
    }

    [Fact]
    public async Task AnEnvOverrideSurvivesTheMerge()
    {
        string path = Write("s.json", SessionSamples.Read("full.json"));

        ImportResult result = await Import(new FakeSessionImporter(), path, Context(key: "nightly", keySource: EnvironmentKeySource.Override));

        Assert.Equal("nightly", result.Sessions[0].Environment!.Key);
        Assert.Equal(EnvironmentKeySource.Override, result.Sessions[0].Environment!.KeySource);
    }

    [Fact]
    public void AFileOverrideSurvivesABuiltContextKey()
    {
        SessionEnvironment merged = SessionStamping.Merge(
            Context().Environment,
            new SessionEnvironment { Key = "gpu-pool", KeySource = EnvironmentKeySource.Override });

        Assert.Equal("gpu-pool", merged.Key);
        Assert.Equal(EnvironmentKeySource.Override, merged.KeySource);
    }

    [Fact]
    public async Task ASkippedExecutionBecomesXPD004()
    {
        // future-minor.json has one execution with an outcome from a newer minor.
        ImportResult result = await Import(new FakeSessionImporter(), Write("s.json", SessionSamples.Read("future-minor.json")), Context());

        Assert.Single(result.Sessions);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.ExecutionSkipped, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.False(result.HasErrors);
    }

    [Fact]
    public async Task ABadLineIsSkippedAndTheRestIsRead()
    {
        ImportResult result = await Import(new FakeLineImporter(), Write("a.lines", "Shop.Tests.A passed\n- failed\nShop.Tests.B failed\n"), Context());

        Assert.Equal(2, result.Sessions[0].Executions.Count);
        Assert.Equal(DiagnosticCodes.ExecutionSkipped, Assert.Single(result.Diagnostics).Code);
    }

    public static TheoryData<string, string, string> UnreadableFiles() => new()
    {
        { "s.json", "{\"schemaVersion\": \"1.0\", \"producer\": {", DiagnosticCodes.InputUnreadable },
        { "s.json", "{\"schemaVersion\": 1}", DiagnosticCodes.InputUnreadable },
        { "s.json", SessionSamples.Read("future-major.json"), DiagnosticCodes.SchemaVersionUnsupported },
    };

    [Theory]
    [MemberData(nameof(UnreadableFiles))]
    public async Task AnUnreadableFileGivesADiagnosticNotAnException(string name, string content, string code)
    {
        ImportResult result = await Import(new FakeSessionImporter(), Write(name, content), Context());

        Assert.Empty(result.Sessions);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(code, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.True(result.HasErrors);
    }

    [Fact]
    public async Task AMissingOrMalformedFileGivesADiagnosticNotAnException()
    {
        ImportResult missing = await Import(new FakeLineImporter(), Path.Combine(_directory, "nope.lines"), Context());
        ImportResult malformed = await Import(new FakeLineImporter(), Write("a.lines", "just-one-word\n"), Context());

        Assert.Equal(DiagnosticCodes.InputUnreadable, Assert.Single(missing.Diagnostics).Code);
        Assert.Equal(DiagnosticCodes.InputUnreadable, Assert.Single(malformed.Diagnostics).Code);
    }

    [Fact]
    public void ANewerMajorNamesBothVersions()
    {
        string message = ImportDiagnostics.SchemaVersionUnsupported("s.json", "2.0").Message;

        Assert.Contains("2.0", message, StringComparison.Ordinal);
        Assert.Contains(Xping.Session.SessionSchema.Current, message, StringComparison.Ordinal);
    }

    [Fact]
    public void ABugOrACancellationIsNotADiagnostic()
    {
        Assert.Null(ImportDiagnostics.FromException("x", new OperationCanceledException()));
        Assert.Null(ImportDiagnostics.FromException("x", new InvalidOperationException()));
    }
}

/// <summary>The session fixtures in <c>samples/sessions/v1</c>.</summary>
internal static class SessionSamples
{
    public static string Read(string file) => File.ReadAllText(RepositoryPaths.Combine("samples", "sessions", "v1", file));
}
