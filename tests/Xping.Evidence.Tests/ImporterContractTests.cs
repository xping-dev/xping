// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;
using Xping.Testing;

namespace Xping.Evidence.Tests;

public sealed class ImporterContractTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("xping-evidence-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    // The job's environment as EnvironmentCapture builds it: linux-x64, job "test" unless given.
    private static ImportContext Context(
        string? runId = "42",
        int? runAttempt = 2,
        JobIdentity? job = null,
        string? runnerName = null,
        string? key = null,
        string? envOverride = null)
    {
        SessionEnvironment environment = EnvironmentCapture.Build(
            job ?? new JobIdentity { Name = "test" },
            RunnerFacts.Unknown with { Name = runnerName },
            new HostFacts(RunnerOs.Linux, RunnerArch.X64, CpuCount: null));
        return new(
            runId is null ? null : new RunContext { Provider = CiProvider.GitHub, RunId = runId, RunAttempt = runAttempt, CommitSha = "abc123" },
            key is null ? environment : environment with { Key = key },
            RepositoryRoot: null,
            TimeProvider.System,
            EnvOverride: envOverride);
    }

    private static string Sample(params string[] parts) => RepositoryPaths.Combine(["samples", .. parts]);

    private static string Lines(string file) => Sample("fake-importer", file);

    private string CopyOf(string path, string name)
    {
        string copy = Path.Combine(_directory, name);
        File.Copy(path, copy);
        return copy;
    }

    private static Task<ImportResult> Import(IEvidenceImporter importer, string path, ImportContext context) =>
        importer.ImportAsync(path, context, TestContext.Current.CancellationToken);

    [Fact]
    public async Task AnImporterStampsTheContextsRunAndEnvironment()
    {
        ImportContext context = Context();

        ImportResult result = await Import(new FakeLineImporter(), Lines("one-test.lines"), context);

        TestSession session = Assert.Single(result.Sessions);
        Assert.Equal(context.Run, session.Run);
        Assert.Equal("linux-x64/job:test", session.Environment!.Key);
        Assert.Equal(EnvironmentKeySource.Auto, session.Environment.KeySource);
        Assert.Null(session.StartedAt);
        Assert.Equal([DiagnosticCodes.TestsWithoutFingerprint], result.Diagnostics.Select(d => d.Code));
    }

    [Fact]
    public async Task AnImporterKeysATestFromTheFingerprintLookup()
    {
        FingerprintLookup lookup = FingerprintLookup.From(
        [
            ("Shop.Tests.CartTests.AddsItem", new FingerprintEntry("pin-add", "Shop.Tests.CartTests.AddsItem", false)),
            ("Shop.Tests.SqlCartTests.Removes", new FingerprintEntry("pin-remove", "Shop.Tests.CartTestsBase.Removes", false)),
            ("Shop.Tests.CartTests.Prices", new FingerprintEntry("pin-price", "Shop.Tests.CartTests.Prices", true)),
        ]);

        ImportResult with = await Import(new FakeLineImporter(), Lines("fingerprints.lines"), Context() with { Fingerprints = lookup });
        ImportResult without = await Import(new FakeLineImporter(), Lines("fingerprints.lines"), Context());

        IReadOnlyList<TestIdentity> identities = [.. with.Sessions[0].Executions.Select(e => e.Identity)];
        Assert.Equal(
            ["fp:pin-add", "fp:pin-remove@Shop.Tests.SqlCartTests", "fp:pin-price#1", "fp:pin-price#2", "fqn:Shop.Tests.CartTests.Unknown"],
            identities.Select(i => i.Key));

        // The inherited test: declared on the base, ran on the concrete class.
        Assert.Equal("Shop.Tests.CartTestsBase.Removes", identities[1].FullyQualifiedName);
        Assert.Equal("Shop.Tests.SqlCartTests", identities[1].ConcreteClass);

        // Without the lookup every test is keyed by its run name, the inherited one included.
        Assert.Equal(
            ["fqn:Shop.Tests.CartTests.AddsItem", "fqn:Shop.Tests.SqlCartTests.Removes", "fqn:Shop.Tests.CartTests.Prices#1", "fqn:Shop.Tests.CartTests.Prices#2", "fqn:Shop.Tests.CartTests.Unknown"],
            without.Sessions[0].Executions.Select(e => e.Identity.Key));
        Assert.All(without.Sessions[0].Executions, e => Assert.Null(e.Identity.ConcreteClass));

        Diagnostic unfingerprinted = Assert.Single(with.Diagnostics);
        Assert.Equal(DiagnosticCodes.TestsWithoutFingerprint, unfingerprinted.Code);
        Assert.Contains("1 test has no fingerprint", unfingerprinted.Message, StringComparison.Ordinal);
        Assert.Contains("Shop.Tests.CartTests.Unknown", unfingerprinted.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TestsWithoutAFingerprintGiveOneXPD005PerFile()
    {
        string many = Lines("many.lines");
        string copy = CopyOf(many, "copy.lines");

        Diagnostic[] diagnostics =
        [
            .. (await Import(new FakeLineImporter(), many, Context())).Diagnostics,
            .. (await Import(new FakeLineImporter(), copy, Context())).Diagnostics,
        ];

        Assert.Equal([many, copy], diagnostics.Select(d => d.File));
        Assert.All(diagnostics, d =>
        {
            Assert.Equal(DiagnosticCodes.TestsWithoutFingerprint, d.Code);
            Assert.Equal(DiagnosticSeverity.Info, d.Severity);

            // Seven tests (two cases of one method count once); the first five are named.
            Assert.StartsWith("7 tests have no fingerprint", d.Message, StringComparison.Ordinal);
            Assert.Contains("Shop.Tests.A, Shop.Tests.B, Shop.Tests.C, Shop.Tests.D, Shop.Tests.E and 2 more.", d.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("Shop.Tests.F", d.Message, StringComparison.Ordinal);
        });

        // Every test fingerprinted: nothing to say.
        FingerprintLookup all = FingerprintLookup.From(
            [.. "ABDEFG".Select(c => ("Shop.Tests." + c, new FingerprintEntry("pin-" + c, "Shop.Tests." + c, false))),
             ("Shop.Tests.C", new FingerprintEntry("pin-C", "Shop.Tests.C", true))]);
        Assert.Empty((await Import(new FakeLineImporter(), many, Context() with { Fingerprints = all })).Diagnostics);
    }

    [Fact]
    public async Task ADemotedMethodGivesXPD006()
    {
        ImportResult result = await Import(new FakeLineImporter(), Lines("demoted.lines"), Context());

        Assert.Equal(
            ["fqn:Shop.Tests.CartTests.Customers", "fqn:Shop.Tests.CartTests.Customers", "fqn:Shop.Tests.CartTests.Prices#1", "fqn:Shop.Tests.CartTests.Prices#2"],
            result.Sessions[0].Executions.Select(e => e.Identity.Key));

        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == DiagnosticCodes.CaseIdUnsafe);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal(Lines("demoted.lines"), diagnostic.File);
        Assert.Contains("Shop.Tests.CartTests.Customers", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("typeNameOnly", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("Shop.Tests.CartTests.Customers(Shop.Tests.Customer)", diagnostic.Message, StringComparison.Ordinal);
        Assert.False(result.HasErrors);
    }

    [Fact]
    public void AFileRunValueFillsOnlyWhatTheContextLacks()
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
    }

    [Fact]
    public void PullRequestsOfDifferentNumbersAreNotMixed()
    {
        RunContext run = SessionStamping.Merge(
            new RunContext { Provider = CiProvider.GitHub, PullRequest = new PullRequestInfo { Number = 8 } },
            new RunContext { Provider = CiProvider.GitHub, PullRequest = new PullRequestInfo { Number = 7, HeadBranch = "old" } })!;

        Assert.Equal(new PullRequestInfo { Number = 8 }, run.PullRequest);
    }

    [Fact]
    public void AFilesOwnAttemptOfTheSameRunIsKept()
    {
        // An earlier attempt's session, selected for a leg the re-run didn't repeat (Spec 008 §9).
        RunContext context = new() { Provider = CiProvider.GitHub, RunId = "42", RunAttempt = 3 };

        Assert.Equal(1, SessionStamping.Merge(context, new RunContext { Provider = CiProvider.GitHub, RunId = "42", RunAttempt = 1 })!.RunAttempt);
        Assert.Equal(3, SessionStamping.Merge(context, new RunContext { Provider = CiProvider.GitHub, RunId = "42" })!.RunAttempt);
        Assert.Equal(3, SessionStamping.Merge(context, new RunContext { Provider = CiProvider.GitHub, RunId = "7", RunAttempt = 1 })!.RunAttempt);
        Assert.Equal(3, SessionStamping.Merge(context, new RunContext { Provider = CiProvider.GitLab, RunId = "42", RunAttempt = 1 })!.RunAttempt);
    }

    [Fact]
    public void AFilesEnvironmentWinsWhole()
    {
        // record may run in another job than the one that ran the tests: its runner and job are not the file's.
        var file = new SessionEnvironment
        {
            Key = "file-key",
            KeySource = EnvironmentKeySource.Auto,
            RunnerClass = new RunnerClass { Os = RunnerOs.Windows, Image = "win22" },
            Job = new JobIdentity { Name = "other", MatrixLeg = "net8.0" },
            Runner = new RunnerInfo { CpuCount = 4 },
        };

        Assert.Same(file, SessionStamping.Merge(Context(job: new JobIdentity { Name = "test" }).Environment, null, file, inCi: true));
    }

    [Fact]
    public void AJoblessFileInCiTakesTheContextsEnvironment()
    {
        // Spec 024 §7.1: an SDK that saw no provider wrote a host-only key, the same as a laptop's.
        var file = new SessionEnvironment
        {
            Key = "macos-arm64",
            KeySource = EnvironmentKeySource.Auto,
            RunnerClass = new RunnerClass { Os = RunnerOs.MacOS, Arch = RunnerArch.Arm64 },
        };
        SessionEnvironment context = Context().Environment;

        Assert.Equal("linux-x64/job:test", SessionStamping.Merge(context, null, file, inCi: true).Key);
        Assert.Equal("linux-x64/job:test/leg:pg16", SessionStamping.Merge(context, "pg16", file, inCi: true).Key);
        Assert.Same(file, SessionStamping.Merge(context, "pg16", file, inCi: false));
    }

    [Fact]
    public void AFileWithoutAnEnvironmentTakesTheContexts()
    {
        SessionEnvironment merged = SessionStamping.Merge(Context().Environment, null, null, inCi: true);

        Assert.Equal("linux-x64/job:test", merged.Key);
        Assert.Equal(new JobIdentity { Name = "test" }, merged.Job);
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
        string path = Lines("one-test.lines");

        ImportResult first = await Import(new FakeLineImporter(), path, Context());
        ImportResult second = await Import(new FakeLineImporter(), path, Context());

        Assert.Equal(first.Sessions[0].SessionId, second.Sessions[0].SessionId);
    }

    [Fact]
    public async Task IdenticalFilesFromTwoMatrixLegsGetDifferentSessionIds()
    {
        string a = Lines("one-test.lines");
        string b = CopyOf(a, "b.lines");

        Guid legA = (await Import(new FakeLineImporter(), a, Context(job: new JobIdentity { Name = "test", MatrixLeg = "1" }))).Sessions[0].SessionId;
        Guid legB = (await Import(new FakeLineImporter(), b, Context(job: new JobIdentity { Name = "test", MatrixLeg = "2" }))).Sessions[0].SessionId;
        Guid rerun = (await Import(new FakeLineImporter(), a, Context(runAttempt: 3, job: new JobIdentity { Name = "test", MatrixLeg = "1" }))).Sessions[0].SessionId;

        Assert.Equal(3, new[] { legA, legB, rerun }.Distinct().Count());
    }

    [Fact]
    public async Task IdenticalFilesFromTwoEnvLegsGetDifferentSessionIds()
    {
        string a = Lines("one-test.lines");
        string b = CopyOf(a, "b.lines");

        Guid legA = (await Import(new FakeLineImporter(), a, Context(envOverride: "pg15"))).Sessions[0].SessionId;
        Guid legB = (await Import(new FakeLineImporter(), b, Context(envOverride: "pg16"))).Sessions[0].SessionId;

        Assert.NotEqual(legA, legB);
    }

    [Fact]
    public void TheSessionIdIsAUuidV5InTheXpingNamespace()
    {
        // Computed with Python's uuid.uuid5 over the name §7 defines:
        // ''.join(f"{len(v)}:{v}" for v in [sha256_hex, "0", "42", "2", "linux-x64/test"]).
        ImportContext context = Context(key: "linux-x64/test");

        Assert.Equal(new Guid("8b3f462c-7f7d-5574-96e4-62295902111b"), SessionIds.Version5(SessionIds.Namespace, "hello"));
        Assert.Equal(
            new Guid("7ccea847-7eba-50ca-8871-0f849461ba68"),
            SessionIds.Derive("Shop.Tests.A passed\n"u8, 0, context));
    }

    [Fact]
    public async Task EnvSetsTheLegOnAFileWrittenInThisJob()
    {
        // full.json was written in job "test", leg net8.0, on runner "GitHub Actions 17": this job.
        string path = Sample("sessions", "v1", "full.json");
        ImportContext context = Context(
            job: new JobIdentity { Name = "test", MatrixLeg = "net8.0" }, runnerName: "GitHub Actions 17", envOverride: "nightly");

        SessionEnvironment environment = (await Import(new FakeSessionImporter(), path, context)).Sessions[0].Environment!;

        Assert.Equal("nightly", environment.Job!.MatrixLeg);
        Assert.Equal("linux-x64/image:ubuntu24/pool:Azure Pipelines/job:test/leg:nightly", environment.Key);
        Assert.Equal(EnvironmentKeySource.Override, environment.KeySource);
        Assert.Equal("ubuntu24", environment.RunnerClass!.Image);
    }

    [Theory]
    [InlineData("upload", "net8.0", "GitHub Actions 17")]
    [InlineData("test", "net8.0", "GitHub Actions 18")]
    public async Task EnvLeavesOtherJobsSessionsAlone(string job, string leg, string runner)
    {
        // Another job, or the same job name on another runner (a fan-in job reading uploaded sessions).
        string path = Sample("sessions", "v1", "full.json");
        ImportContext context = Context(job: new JobIdentity { Name = job, MatrixLeg = leg }, runnerName: runner, envOverride: "nightly");

        SessionEnvironment environment = (await Import(new FakeSessionImporter(), path, context)).Sessions[0].Environment!;

        Assert.Equal("net8.0", environment.Job!.MatrixLeg);
        Assert.Equal("linux-x64/test[net8.0]", environment.Key);
        Assert.Equal(EnvironmentKeySource.Auto, environment.KeySource);
    }

    [Fact]
    public void EnvLeavesAnotherLegsLeftoversAlone()
    {
        // An uncleaned self-hosted workspace: the same job and runner, another provider leg.
        var leftover = new SessionEnvironment
        {
            Key = "linux-x64/job:rspec/leg:2.7, mysql",
            KeySource = EnvironmentKeySource.Auto,
            RunnerClass = new RunnerClass { Os = RunnerOs.Linux, Arch = RunnerArch.X64 },
            Job = new JobIdentity { Name = "rspec", MatrixLeg = "2.7, mysql" },
            Runner = new RunnerInfo { Name = "box-1" },
        };
        SessionEnvironment context = Context(job: new JobIdentity { Name = "rspec", MatrixLeg = "3.0, pg" }, runnerName: "box-1").Environment;

        Assert.Same(leftover, SessionStamping.Merge(context, "nightly", leftover, inCi: true));
        Assert.Equal(
            "linux-x64/job:rspec/leg:nightly",
            SessionStamping.Merge(context, "nightly", leftover with { Job = context.Job }, inCi: true).Key);
    }

    [Fact]
    public void AFileOverrideKeepsItsStoredKey()
    {
        SessionEnvironment merged = SessionStamping.Merge(
            Context().Environment,
            null,
            new SessionEnvironment { Key = "linux-x64/job:other/leg:gpu", KeySource = EnvironmentKeySource.Override, Job = new JobIdentity { Name = "other" } },
            inCi: true);

        Assert.Equal("linux-x64/job:other/leg:gpu", merged.Key);
        Assert.Equal(EnvironmentKeySource.Override, merged.KeySource);
    }

    [Fact]
    public async Task ASkippedExecutionBecomesXPD004()
    {
        // future-minor.json has one execution with an outcome from a newer minor.
        ImportResult result = await Import(new FakeSessionImporter(), Sample("sessions", "v1", "future-minor.json"), Context());

        Assert.Single(result.Sessions);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.ExecutionSkipped, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.False(result.HasErrors);
    }

    [Fact]
    public async Task BadLinesAreSkippedAndTheRestIsReadWhateverTheLineEndings()
    {
        // CRLF, a line with no name and an outcome that isn't one.
        ImportResult result = await Import(new FakeLineImporter(), Lines("crlf.lines"), Context());

        Diagnostic[] skipped = [.. result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning)];
        Assert.Equal(["Shop.Tests.A", "Shop.Tests.C"], result.Sessions[0].Executions.Select(e => e.Identity.FullyQualifiedName));
        Assert.Equal([1, 2], skipped.Select(d => d.Line - 1));
        Assert.All(skipped, d => Assert.Equal(DiagnosticCodes.ExecutionSkipped, d.Code));
    }

    [Theory]
    [InlineData("invalid", "truncated.json", DiagnosticCodes.InputUnreadable)]
    [InlineData("invalid", "numeric-version.json", DiagnosticCodes.InputUnreadable)]
    [InlineData("v1", "future-major.json", DiagnosticCodes.SchemaVersionUnsupported)]
    public async Task AnUnreadableFileGivesADiagnosticNotAnException(string folder, string file, string code)
    {
        ImportResult result = await Import(new FakeSessionImporter(), Sample("sessions", folder, file), Context());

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
        ImportResult malformed = await Import(new FakeLineImporter(), Lines("malformed.lines"), Context());

        Assert.Equal(DiagnosticCodes.InputUnreadable, Assert.Single(missing.Diagnostics).Code);
        Assert.Equal(DiagnosticCodes.InputUnreadable, Assert.Single(malformed.Diagnostics).Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad\0path")]
    public async Task AnInvalidPathGivesADiagnosticNotAnException(string path)
    {
        ImportResult result = await Import(new FakeLineImporter(), path, Context());

        Assert.Equal(DiagnosticCodes.InputUnreadable, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public async Task ADirectoryIsReportedAsADirectory()
    {
        ImportResult result = await Import(new FakeSessionImporter(), _directory, Context());

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.InputUnreadable, diagnostic.Code);
        Assert.Contains("directory", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AWrappedParseErrorIsStillADiagnostic()
    {
        // XmlSerializer wraps the XmlException it hit.
        var wrapped = new InvalidOperationException("There is an error in XML document (3, 7).", new System.Xml.XmlException("Unexpected end of file.", null, 3, 7));

        Diagnostic? diagnostic = ImportDiagnostics.FromException("r.trx", wrapped);

        Assert.Equal(DiagnosticCodes.InputUnreadable, diagnostic?.Code);
        Assert.Equal(3, diagnostic?.Line);
        Assert.Null(ImportDiagnostics.FromException("r.trx", new InvalidOperationException("a bug", new InvalidOperationException("another"))));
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
