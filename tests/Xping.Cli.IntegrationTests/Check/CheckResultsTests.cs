// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Xping.Analyzers.CSharp;
using Xping.Cli.Check;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Results;
using Xping.Evidence;
using Xping.Reporters.Json;
using Xping.Testing;
using Xping.Testing.Cli;

namespace Xping.Cli.IntegrationTests.Check;

/// <summary>
/// <c>xping check</c>'s results (Spec 038 §4.4, phase 2): the listing, the identity scan, the import
/// and its exit codes, over a real git repository and the result samples.
/// </summary>
public sealed class CheckResultsTests : IDisposable
{
    private const string Tests = """
        using Xunit;

        namespace Acme.Tests;

        public class CartTests
        {
            [Fact]
            public void AddCounts() => Assert.True(true);
        }
        """;

    private static readonly string JUnit = RepositoryPaths.Combine("samples", "results", "junit", "generic", "basic.xml");
    private static readonly string Truncated = RepositoryPaths.Combine("samples", "results", "junit", "invalid", "truncated.xml");
    private static readonly string Session = RepositoryPaths.Combine("samples", "sessions", "v1", "minimal.json");

    private readonly List<IDisposable> _cleanup = [];

    public void Dispose()
    {
        foreach (IDisposable item in _cleanup)
            item.Dispose();
    }

    /// <summary>main: a test; feature: a README. No rule blocks, so the exit code is the results'.</summary>
    private TempGitRepo Repo()
    {
        TempGitRepo repo = TempGitRepo.Init();
        _cleanup.Add(repo);
        repo.Commit("base", ("tests/CartTests.cs", Tests));
        repo.Run("checkout", "-q", "-b", "feature");
        repo.Commit("docs", ("README.md", "# Acme\n"));
        return repo;
    }

    // Result files go in the working tree, untracked, as a test job leaves them.
    private static string Place(TempGitRepo repo, string sample, string relative)
    {
        string path = Path.Combine(repo.Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(sample, path);
        return relative;
    }

    private static (int ExitCode, string Output, string Error) Check(
        string root, ResultServices? results, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = TestCli.Run(
            ["check", "--base", "main", "--format", "json", .. args],
            output,
            error,
            configureServices: services =>
            {
                services.AddSingleton<Hosting.IWorkspace>(new StubWorkspace(root));
                if (results is not null)
                    services.AddSingleton(results);
            });
        return (exitCode, output.ToString(), error.ToString());
    }

    private static CheckResult Read(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return CheckResultReader.Read(stream).Result ?? throw new InvalidOperationException("Not a check result: " + json);
    }

    private static string[] Codes(CheckResult result) => [.. result.Diagnostics.Select(d => d.Code)];

    [Fact]
    public void JUnitResultsAreImportedIntoTheInputs()
    {
        TempGitRepo repo = Repo();
        string junit = Place(repo, JUnit, "out/junit.xml");

        var (exitCode, output, _) = Check(repo.Root, null, "--results", junit);

        Assert.Equal(ExitCodes.Success, exitCode);
        CheckResult result = Read(output);
        Assert.Equal([new ResultFileInput("out/junit.xml", ResultFormats.JUnit, ResultFileState.Imported, 1, 3)], result.Inputs.Results);
        Assert.Contains(CheckStages.Import, result.Timing!.Stages.Select(stage => stage.Name));

        // XP005 ran on the results: no XPD029 names them.
        Assert.DoesNotContain(
            result.Diagnostics,
            d => d.Code == DiagnosticCodes.RuleSkipped && d.Message.Contains("XP005", StringComparison.Ordinal));
    }

    [Fact]
    public void NoResultsIsAPassWithXPD029()
    {
        TempGitRepo repo = Repo();

        var (exitCode, output, _) = Check(repo.Root, null);

        Assert.Equal(ExitCodes.Success, exitCode);
        CheckResult result = Read(output);
        Assert.Empty(result.Inputs.Results);
        Assert.Contains(
            result.Diagnostics,
            d => d.Code == DiagnosticCodes.RuleSkipped && d.Message.Contains("XP005", StringComparison.Ordinal));
    }

    [Fact]
    public void MalformedJUnitExits2WithFileLineAndColumn()
    {
        TempGitRepo repo = Repo();
        string truncated = Place(repo, Truncated, "out/truncated.xml");

        var (exitCode, output, error) = Check(repo.Root, null, "--results", truncated);

        Assert.Equal(ExitCodes.InputError, exitCode);
        CheckResult result = Read(output);
        Assert.Equal(CheckOutcome.Error, result.Outcome);
        Diagnostic malformed = Assert.Single(result.Diagnostics, d => d.Code == DiagnosticCodes.InputUnreadable);
        Assert.Equal(6, malformed.Line);
        Assert.Equal(1, malformed.Column);
        Assert.EndsWith("truncated.xml", malformed.File, StringComparison.Ordinal);
        Assert.Equal([new ResultFileInput("out/truncated.xml", ResultFormats.JUnit, ResultFileState.Failed, 0, 0)], result.Inputs.Results);
        Assert.Empty(result.Findings);
        Assert.Contains("out/truncated.xml:6:1:", error, StringComparison.Ordinal);
    }

    [Fact]
    public void AListingErrorStillImportsEveryOtherFile()
    {
        TempGitRepo repo = Repo();
        string truncated = Place(repo, Truncated, "out/truncated.xml");
        string junit = Place(repo, JUnit, "out/junit.xml");

        File.WriteAllText(Path.Combine(repo.Root, "out", "notes.txt"), "not a result file\n");

        var (exitCode, output, error) = Check(repo.Root, null, "--results", "out/notes.txt", truncated, junit);

        // The unknown literal file (XPD001) doesn't stop the import: the truncated one is still read.
        Assert.Equal(ExitCodes.InputError, exitCode);
        CheckResult result = Read(output);
        Assert.Contains(DiagnosticCodes.InputFormatUnknown, Codes(result));
        Assert.Contains(DiagnosticCodes.InputUnreadable, Codes(result));
        Assert.Equal(
            [ResultFileState.Imported, ResultFileState.Failed],
            result.Inputs.Results.Select(file => file.State));
        Assert.Contains("notes.txt", error, StringComparison.Ordinal);
        Assert.Contains("out/truncated.xml:6:1:", error, StringComparison.Ordinal);
    }

    [Fact]
    public void ABadResultsPatternIsAUsageError()
    {
        TempGitRepo repo = Repo();

        var (exitCode, output, error) = Check(repo.Root, null, "--results", "out/*/report?.xml");

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Empty(output);
        Assert.Contains(DiagnosticCodes.ConfigInvalid, error, StringComparison.Ordinal);
    }

    [Fact]
    public void TheIdentityScanRunsOnlyForJUnitOrTrx()
    {
        TempGitRepo repo = Repo();

        // Untracked and unparseable: the scan reads the working tree, and XPD027 names it.
        File.WriteAllText(Path.Combine(repo.Root, "tests", "BrokenTests.cs"), "public class BrokenTests { void (");
        string session = Place(repo, Session, "out/session.json");
        string junit = Place(repo, JUnit, "out/junit.xml");

        CountingScanner sessionScanner = new();
        var (sessionExit, sessionOutput, _) = Check(repo.Root, Services(sessionScanner), "--results", session);
        Assert.Equal(ExitCodes.Success, sessionExit);
        Assert.Equal(0, sessionScanner.Scans);
        Assert.DoesNotContain(DiagnosticCodes.IdentityScanIncomplete, Codes(Read(sessionOutput)));

        CountingScanner junitScanner = new();
        var (junitExit, junitOutput, _) = Check(repo.Root, Services(junitScanner), "--results", session, junit);
        Assert.Equal(ExitCodes.Success, junitExit);
        Assert.Equal(1, junitScanner.Scans);
        Diagnostic incomplete = Assert.Single(Read(junitOutput).Diagnostics, d => d.Code == DiagnosticCodes.IdentityScanIncomplete);
        Assert.Contains("tests/BrokenTests.cs", incomplete.Message, StringComparison.Ordinal);

        static ResultServices Services(CountingScanner scanner) => ResultServices.Default with { Scanners = [scanner] };
    }

    [Fact]
    public void AnExceptionInImportExits70()
    {
        TempGitRepo repo = Repo();
        string junit = Place(repo, JUnit, "out/junit.xml");
        ResultServices throwing = ResultServices.Default with { Importers = [new ThrowingImporter()] };

        var (exitCode, output, error) = Check(repo.Root, throwing, "--results", "out/missing.xml", junit);

        // A bug is reported as a bug (§6.3 rule 4), with the listing's XPD002 beside it.
        Assert.Equal(ExitCodes.InternalError, exitCode);
        string[] codes = Codes(Read(output));
        Assert.Contains(DiagnosticCodes.InputUnreadable, codes);
        Assert.Contains(DiagnosticCodes.InternalError, codes);
        Assert.Contains("xping: internal error: importer broke", error, StringComparison.Ordinal);
    }

    [Fact]
    public void EnvReachesTheImportAsItsOverride()
    {
        TempGitRepo repo = Repo();
        string junit = Place(repo, JUnit, "out/junit.xml");
        CapturingImporter capturing = new();
        ResultServices services = ResultServices.Default with { Importers = [capturing] };

        var (exitCode, _, _) = Check(repo.Root, services, "--env", "windows-pg16", "--results", junit);

        // Spec 024 §7: the leg goes in as the override, not into the captured environment.
        Assert.Equal(ExitCodes.Success, exitCode);
        ImportContext context = Assert.Single(capturing.Contexts);
        Assert.Equal("windows-pg16", context.EnvOverride);
        Assert.NotEqual("windows-pg16", context.Environment.Job?.MatrixLeg);
        Assert.Equal("windows-pg16", context.JobEnvironment.Job?.MatrixLeg);
    }

    private sealed class CapturingImporter : IEvidenceImporter
    {
        private readonly Xping.Evidence.JUnit.JUnitImporter _inner = new(XpingApp.Version);

        public List<ImportContext> Contexts { get; } = [];

        public EvidenceFormat Format => _inner.Format;

        public bool CanRead(string path, ReadOnlyMemory<byte> head) => _inner.CanRead(path, head);

        public Task<ImportResult> ImportAsync(string path, ImportContext context, CancellationToken cancellationToken)
        {
            Contexts.Add(context);
            return _inner.ImportAsync(path, context, cancellationToken);
        }
    }

    private sealed class CountingScanner : IIdentityScanner
    {
        private readonly CSharpIdentityScanner _inner = new();

        public int Scans { get; private set; }

        public IReadOnlyList<string> Languages => _inner.Languages;

        public IdentityScan Scan(IReadOnlyList<SourceFile> files, CancellationToken cancellationToken)
        {
            Scans++;
            return _inner.Scan(files, cancellationToken);
        }
    }

    private sealed class ThrowingImporter : IEvidenceImporter
    {
        public EvidenceFormat Format => EvidenceFormat.JUnit;

        public bool CanRead(string path, ReadOnlyMemory<byte> head) => true;

        public Task<ImportResult> ImportAsync(string path, ImportContext context, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("importer broke");
    }
}
