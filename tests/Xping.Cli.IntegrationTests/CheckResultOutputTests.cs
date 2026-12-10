// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xping.Cli.Commands;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Reporters;
using Xping.Reporters.Json;
using Xping.Reporters.Text;
using Xping.Testing;
using Xping.Testing.Cli;

namespace Xping.Cli.IntegrationTests;

/// <summary>When <c>check</c> writes a result, and where (Spec 007 §7, §11).</summary>
public sealed class CheckResultOutputTests : IDisposable
{
    private static readonly string InvalidConfig =
        File.ReadAllText(RepositoryPaths.Combine("samples", "config", "invalid", "unknown-key.xping.yml"));

    // Matches SecretScrubber's GitHub token pattern; never registered, so only the pattern can remove it.
    private const string Token = "ghp_0123456789abcdefghijklmnopqrstuvwxyzAB";

    private readonly TempDirectory _repo = new();

    public void Dispose() => _repo.Dispose();

    // Committed: check reads the head config from the commit (Spec 038 §4.3). With --base HEAD the
    // diff is empty and the head file is the one that fails.
    private async Task InitRepoWithInvalidConfigAsync()
    {
        _repo.Write(".xping.yml", InvalidConfig);
        await CommitAllAsync();
    }

    private async Task CommitAllAsync()
    {
        await XpingProcess.GitAsync(_repo.Path, "init", "-q");
        await XpingProcess.GitAsync(_repo.Path, "add", "-A");
        await XpingProcess.GitAsync(
            _repo.Path, "-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false", "commit", "-q", "--no-verify", "-m", "init");
    }

    private static (int ExitCode, string Output, string Error) RunInProcess(
        IWorkspace workspace, IReporterFactory? reporters, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = TestCli.Run(args, output, error, configureServices: services =>
        {
            services.AddSingleton(workspace);
            if (reporters is not null)
                services.AddSingleton(reporters);
        });
        return (exitCode, output.ToString(), error.ToString());
    }

    private static JsonElement ParseOne(string json)
    {
        // JsonDocument refuses trailing content, so this also proves stdout holds one document.
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string[] Codes(JsonElement result) =>
        [.. result.GetProperty("diagnostics").EnumerateArray().Select(d => d.GetProperty("code").GetString()!)];

    [Fact]
    public async Task ACheckWithAnInvalidConfigWritesAnErrorResult()
    {
        await InitRepoWithInvalidConfigAsync();

        var (exitCode, output, error) = await XpingProcess.RunAsync(_repo.Path, "check", "--base", "HEAD", "--format", "json");

        Assert.Equal(ExitCodes.InputError, exitCode);
        JsonElement result = ParseOne(output);
        Assert.Equal("error", result.GetProperty("outcome").GetString());
        Assert.Equal(ExitCodes.InputError, result.GetProperty("exitCode").GetInt32());
        Assert.Equal([DiagnosticCodes.ConfigInvalid], Codes(result));
        Assert.False(result.TryGetProperty("policy", out _));
        Assert.Empty(result.GetProperty("findings").EnumerateArray());
        Assert.Contains(".xping.yml:3:1: unknown key 'polcy' at the root; did you mean 'policy'?", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnErrorResultGoesToTheOutputFile()
    {
        await InitRepoWithInvalidConfigAsync();

        var (exitCode, output, _) = await XpingProcess.RunAsync(
            _repo.Path, "check", "--base", "HEAD", "--format", "json", "--output", "result.json");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Empty(output);
        JsonElement result = ParseOne(await File.ReadAllTextAsync(
            Path.Combine(_repo.Path, "result.json"), TestContext.Current.CancellationToken));
        Assert.Equal("error", result.GetProperty("outcome").GetString());
        Assert.Equal([DiagnosticCodes.ConfigInvalid], Codes(result));
    }

    [Fact]
    public void AnInternalErrorInCheckWritesAnErrorResult()
    {
        string root = Path.Combine(Path.GetTempPath(), "xping-it-" + Guid.NewGuid().ToString("N"));
        var workspace = new StubWorkspace(root)
        {
            Failure = new InvalidOperationException($"cannot read {Path.Combine(root, "src", "A.cs")} with {Token}"),
        };

        var (exitCode, output, error) = RunInProcess(workspace, null, "check", "--format", "json");

        Assert.Equal(ExitCodes.InternalError, exitCode);
        JsonElement result = ParseOne(output);
        Assert.Equal("error", result.GetProperty("outcome").GetString());
        Assert.Equal(ExitCodes.InternalError, result.GetProperty("exitCode").GetInt32());
        Assert.Equal([DiagnosticCodes.InternalError], Codes(result));
        Assert.Equal(
            // The message keeps the path's own separator; only the root goes.
            $"System.InvalidOperationException: cannot read {Path.Combine("src", "A.cs")} with {SecretScrubber.Placeholder}",
            result.GetProperty("diagnostics")[0].GetProperty("message").GetString());
        Assert.DoesNotContain(Token, output, StringComparison.Ordinal);
        Assert.DoesNotContain(root, output, StringComparison.OrdinalIgnoreCase);

        // stderr gets the line any command's internal error gets, scrubbed.
        Assert.Contains("xping: internal error: cannot read", error, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, error, StringComparison.Ordinal);
    }

    [Fact]
    public void AReporterFailureDoesNotHideTheInternalError()
    {
        var reporter = new FakeReporter { Failure = new IOException("Broken pipe") };
        var workspace = new StubWorkspace(_repo.Path) { Failure = new InvalidOperationException("the real failure") };

        var (exitCode, _, error) = RunInProcess(workspace, reporter, "check", "--format", "json");

        Assert.Equal(ExitCodes.InternalError, exitCode);
        Assert.Single(reporter.Results);
        Assert.Contains("xping: internal error: the real failure", error, StringComparison.Ordinal);
        Assert.DoesNotContain("Broken pipe", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NonAsciiTextOnStdoutIsUtf8()
    {
        // The unknown key is quoted in the diagnostic, so the result holds non-ASCII text.
        _repo.Write(".xping.yml", "polcé→: {}\n");
        await CommitAllAsync();

        var (exitCode, output, _) = await XpingProcess.RunAsync(_repo.Path, "check", "--base", "HEAD", "--format", "json");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains(
            ParseOne(output).GetProperty("diagnostics").EnumerateArray(),
            d => d.GetProperty("message").GetString() == "unknown key 'polcé→' at the root");
    }

    [Fact]
    public async Task StdoutGetsTheWritersBytes()
    {
        _repo.Write(".xping.yml", InvalidConfig);
        var reporter = new FakeReporter();
        RunInProcess(new StubWorkspace(_repo.Path), reporter, "check", "--format", "json");
        CheckResult result = Assert.Single(reporter.Results) with
        {
            Diagnostics = [DiagnosticCodes.Create(DiagnosticCodes.ConfigInvalid, "unknown key 'polcé→'")],
        };

        // As Program wires it: text through the UTF-8 writer, JSON to the raw stream under it.
        using var stdout = new MemoryStream();
        TextWriter writer = Program.StandardOutput(stdout);
        var destination = new StandardOutputDestination(stdout, writer, ReportGlyphs.Unicode);
        Assert.Empty(await new JsonReporter(destination, MessageScrubber.PatternsOnly).ReportAsync(result, TestContext.Current.CancellationToken));
        using var expected = new MemoryStream();
        CheckResultJson.Write(result, expected);

        Assert.Equal(expected.ToArray(), stdout.ToArray());
    }

    [Fact]
    public async Task AnErrorResultHoldsNoAbsolutePath()
    {
        await InitRepoWithInvalidConfigAsync();

        var (exitCode, output, _) = await XpingProcess.RunAsync(_repo.Path, "check", "--base", "HEAD", "--format", "json");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.NotEmpty(output);

        // By directory name: git may name the repo through a symlink (/private/var on macOS).
        Assert.DoesNotContain(Path.GetFileName(_repo.Path), output, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("check", "--format", "json", "--no-such-option")]
    [InlineData("check", "--format", "xml")]
    public async Task AParseErrorWritesNoResult(params string[] args)
    {
        await InitRepoWithInvalidConfigAsync();

        var (exitCode, output, _) = await XpingProcess.RunAsync(_repo.Path, args);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Empty(output);
    }

    [Theory]
    [InlineData("text", ReportFormat.Text)]
    [InlineData("json", ReportFormat.Json)]
    [InlineData("sarif", ReportFormat.Sarif)]
    [InlineData(null, ReportFormat.Text)]
    public void FormatAcceptsTextJsonAndSarifOnly(string? value, ReportFormat expected)
    {
        var reporter = new FakeReporter();

        // No provider and no --base: an error result (Spec 038 §3).
        var (exitCode, _, _) = RunInProcess(
            new StubWorkspace(_repo.Path), reporter, value is null ? ["check"] : ["check", "--format", value]);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Equal(expected, reporter.Format);
        CheckResult result = Assert.Single(reporter.Results);
        Assert.Equal(CheckOutcome.Error, result.Outcome);
        Assert.Equal(DiagnosticCodes.DiffBaseNotFound, Assert.Single(result.Diagnostics).Code);
    }

    [Theory]
    [InlineData("prComment")]
    [InlineData("jobSummary")]
    [InlineData("JSON")]
    [InlineData("xml")]
    public void OtherFormatsAreUsageErrors(string value)
    {
        var reporter = new FakeReporter();

        var (exitCode, _, _) = RunInProcess(new StubWorkspace(_repo.Path), reporter, "check", "--format", value);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Null(reporter.Format);
    }

    [Fact]
    public void AWorkspaceFailureIsAnErrorResultWithACode()
    {
        var reporter = new FakeReporter();
        var workspace = new StubWorkspace(_repo.Path) { Failure = new WorkspaceException("git rev-parse --show-toplevel failed with exit code 128") };

        var (exitCode, _, error) = RunInProcess(workspace, reporter, "check", "--base", "main");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("cannot locate the git repository: git rev-parse --show-toplevel failed", error, StringComparison.Ordinal);
        CheckResult result = Assert.Single(reporter.Results);
        Assert.Equal(CheckMode.Ci, result.Mode);
        Assert.Equal(DiagnosticCodes.WorkspaceUnavailable, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void CheckLocalOutsideARepoIsALocalErrorResult()
    {
        var reporter = new FakeReporter();
        var workspace = new StubWorkspace(_repo.Path) { Failure = new WorkspaceException("git rev-parse --show-toplevel failed with exit code 128") };

        var (exitCode, _, _) = RunInProcess(workspace, reporter, "check", "--local", "--format", "json");

        Assert.Equal(ExitCodes.InputError, exitCode);
        CheckResult result = Assert.Single(reporter.Results);
        Assert.Equal(CheckMode.Local, result.Mode);
        Assert.Equal(DiagnosticCodes.WorkspaceUnavailable, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void AnUnwritableOutputAfterAnInternalErrorExits2()
    {
        // A file where a directory should be: the output can't be written.
        _repo.Write("blocker", "a file");
        string path = Path.Combine(_repo.Path, "blocker", "result.json");
        var workspace = new StubWorkspace(_repo.Path) { Failure = new InvalidOperationException("the real failure") };

        var (exitCode, _, error) = RunInProcess(workspace, null, "check", "--format", "json", "--output", path);

        // Spec 038 §6.3 rule 3: XPD046 wins over 70, and stderr still has the XPD018, then the XPD046.
        Assert.Equal(ExitCodes.InputError, exitCode);
        int internalError = error.IndexOf("System.InvalidOperationException: the real failure", StringComparison.Ordinal);
        int unwritable = error.IndexOf("cannot write", StringComparison.Ordinal);
        Assert.True(internalError >= 0, error);
        Assert.True(unwritable > internalError, error);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void AWrittenOutputAfterAnInternalErrorExits70()
    {
        string path = Path.Combine(_repo.Path, "no-such-dir", "result.json");
        var workspace = new StubWorkspace(_repo.Path) { Failure = new InvalidOperationException("the real failure") };

        var (exitCode, _, error) = RunInProcess(workspace, null, "check", "--format", "json", "--output", path);

        Assert.Equal(ExitCodes.InternalError, exitCode);
        Assert.True(File.Exists(path));
        Assert.Contains("xping: internal error: the real failure", error, StringComparison.Ordinal);
        Assert.DoesNotContain("cannot write", error, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEmptyOutputIsReportedAsUnwritable()
    {
        _repo.Write(".xping.yml", InvalidConfig);

        var (exitCode, output, error) = RunInProcess(
            new StubWorkspace(_repo.Path), null, "check", "--format", "json", "--output", "");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Empty(output);
        Assert.Contains("cannot write", error, StringComparison.Ordinal);
        Assert.DoesNotContain("internal error", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("json")]
    [InlineData("text")]
    public void AnUnwritableOutputExits2(string format)
    {
        _repo.Write(".xping.yml", InvalidConfig);

        // A file where the output's directory should be: no directory can be created there.
        _repo.Write("blocker", "a file");
        string path = Path.Combine(_repo.Path, "blocker", "result.json");

        var (exitCode, output, error) = RunInProcess(
            new StubWorkspace(_repo.Path), null, "check", "--format", format, "--output", path);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Empty(output);

        // Scrubbed: the repository root goes, the path stays recognisable.
        Assert.Contains($"cannot write {Path.Combine("blocker", "result.json")}", error, StringComparison.Ordinal);
        Assert.DoesNotContain(_repo.Path, error, StringComparison.Ordinal);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void CheckWithFormatJsonWritesOneJsonDocument()
    {
        var (exitCode, output, error) = RunInProcess(new StubWorkspace(_repo.Path), null, "check", "--format", "json");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Equal([DiagnosticCodes.DiffBaseNotFound], Codes(ParseOne(output)));
        Assert.EndsWith("}\n", output, StringComparison.Ordinal);

        // The diagnostic is on stderr, not mixed into the JSON.
        Assert.Contains("Pass `--base <ref>`", error, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckWithFormatSarifWritesOneLog()
    {
        var (exitCode, output, error) = RunInProcess(new StubWorkspace(_repo.Path), null, "check", "--format", "sarif");

        Assert.Equal(ExitCodes.InputError, exitCode);
        JsonElement log = ParseOne(output);
        Assert.Equal("2.1.0", log.GetProperty("version").GetString());
        JsonElement run = Assert.Single(log.GetProperty("runs").EnumerateArray());

        // An error log: no results, the diagnostic as a notification.
        Assert.False(run.TryGetProperty("results", out _));
        JsonElement invocation = Assert.Single(run.GetProperty("invocations").EnumerateArray());
        Assert.False(invocation.GetProperty("executionSuccessful").GetBoolean());
        Assert.StartsWith(
            "XPD024 ",
            Assert.Single(invocation.GetProperty("toolExecutionNotifications").EnumerateArray()).GetProperty("message").GetProperty("text").GetString(),
            StringComparison.Ordinal);
        Assert.EndsWith("}\n", output, StringComparison.Ordinal);

        Assert.Contains("Pass `--base <ref>`", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("json")]
    [InlineData("text")]
    [InlineData("sarif")]
    public async Task CheckWithOutputWritesNothingToStdout(string format)
    {
        _repo.Write(".xping.yml", InvalidConfig);
        string path = Path.Combine(_repo.Path, ".xping", "check." + format);

        var (exitCode, output, _) = RunInProcess(
            new StubWorkspace(_repo.Path), null, "check", "--format", format, "--output", path);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Empty(output);
        string written = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        if (format == "json")
            Assert.Equal("error", ParseOne(written).GetProperty("outcome").GetString());
        else if (format == "sarif")
            Assert.Equal("2.1.0", ParseOne(written).GetProperty("version").GetString());
        else
            Assert.Contains("Check failed: invalid input. Exit 2.\n", written, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckWithFormatTextWritesTheTextReport()
    {
        _repo.Write(".xping.yml", InvalidConfig);

        var (exitCode, output, _) = RunInProcess(new StubWorkspace(_repo.Path), null, "check");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("Check failed: invalid input. Exit 2.\nDiagnostics: 1 error (on stderr).\n", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("text")]
    [InlineData("json")]
    public async Task EveryDiagnosticReachesStderrOnce(string format)
    {
        // A config warning RepoConfig prints as it loads, then a result that holds it (scrubbed)
        // and an XPD029 nothing printed yet.
        using var error = new StringWriter();
        using var output = new StringWriter();
        using ServiceProvider services = new ServiceCollection()
            .AddLogging()
            .AddXpingCliServices(output, error, TextReader.Null, Terminals.All(false))
            .AddSingleton<IWorkspace>(new StubWorkspace(_repo.Path))
            .BuildServiceProvider();
        var context = new CliContext(
            output,
            error,
            services.GetRequiredService<IWorkspace>(),
            services.GetRequiredService<IReporterFactory>(),
            TimeProvider.System,
            services.GetRequiredService<ProviderContextSource>());
        var scrubber = new MessageScrubber(_repo.Path, null, SecretScrubber.PatternsOnly);

        Diagnostic warning = DiagnosticCodes.Create(
            DiagnosticCodes.ConfigKeyIgnored, $"unknown key 'later' in {Path.Combine(_repo.Path, ".xping.yml")}", ".xping.yml", 4, 1);
        Diagnostic noResults = new("XPD029", DiagnosticSeverity.Info, "No test results: skipped XP005.");
        RepoConfig.WriteDiagnostics(context, [warning]);
        CheckResult result = CheckResults.Error(
            ExitCodes.InputError,
            CheckMode.Ci,
            CheckInputs.Empty,
            [warning, noResults, DiagnosticCodes.Create(DiagnosticCodes.ConfigInvalid, "unknown key 'polcy'")],
            null,
            ProducerInfo.Xping("0.0.0"),
            scrubber);

        int exitCode = await ResultReporting.ReportAsync(
            context, Enum.Parse<ReportFormat>(format, ignoreCase: true), null, result, scrubber, writeStderr: true, TestContext.Current.CancellationToken);

        Assert.Equal(ExitCodes.InputError, exitCode);
        string stderr = error.ToString();
        Assert.Equal(1, Occurrences(stderr, "unknown key 'later'"));
        Assert.Equal(1, Occurrences(stderr, "No test results: skipped XP005."));
        Assert.Equal(1, Occurrences(stderr, "unknown key 'polcy'"));
        if (format == "text")
            Assert.Contains("\nDiagnostics: 1 error, 1 warning, 1 info (on stderr).\n", output.ToString(), StringComparison.Ordinal);
    }

    private static int Occurrences(string text, string value)
    {
        int count = 0;
        for (int index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + 1, StringComparison.Ordinal))
            count++;
        return count;
    }
}
