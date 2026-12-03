// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xping.Cli.Hosting;
using Xping.Cli.Reporting;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Reporters;
using Xping.Reporters.Json;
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

    private async Task InitRepoWithInvalidConfigAsync()
    {
        _repo.Write(".xping.yml", InvalidConfig);
        await XpingProcess.GitAsync(_repo.Path, "init", "-q");
        await XpingProcess.GitAsync(_repo.Path, "add", "-A");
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

        var (exitCode, output, error) = await XpingProcess.RunAsync(_repo.Path, "check", "--format", "json");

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
            _repo.Path, "check", "--format", "json", "--output", "result.json");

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
        await XpingProcess.GitAsync(_repo.Path, "init", "-q");
        await XpingProcess.GitAsync(_repo.Path, "add", "-A");

        var (exitCode, output, _) = await XpingProcess.RunAsync(_repo.Path, "check", "--format", "json");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains(
            ParseOne(output).GetProperty("diagnostics").EnumerateArray(),
            d => d.GetProperty("message").GetString() == "unknown key 'polcé→' at the root");
    }

    [Fact]
    public async Task RedirectedStdoutGetsTheWritersBytes()
    {
        _repo.Write(".xping.yml", InvalidConfig);
        var reporter = new FakeReporter();
        RunInProcess(new StubWorkspace(_repo.Path), reporter, "check", "--format", "json");
        CheckResult result = Assert.Single(reporter.Results) with
        {
            Diagnostics = [DiagnosticCodes.Create(DiagnosticCodes.ConfigInvalid, "unknown key 'polcé→'")],
        };

        using var stdout = new MemoryStream();
        Assert.Empty(await JsonReporter.ToWriter(Program.StandardOutput(stdout)).ReportAsync(result, TestContext.Current.CancellationToken));
        using var expected = new MemoryStream();
        CheckResultJson.Write(result, expected);

        Assert.Equal(expected.ToArray(), stdout.ToArray());
    }

    [Fact]
    public async Task AnErrorResultHoldsNoAbsolutePath()
    {
        await InitRepoWithInvalidConfigAsync();

        var (exitCode, output, _) = await XpingProcess.RunAsync(_repo.Path, "check", "--format", "json");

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
        _repo.Write(".xping.yml", InvalidConfig);
        var reporter = new FakeReporter();

        var (exitCode, _, _) = RunInProcess(
            new StubWorkspace(_repo.Path), reporter, value is null ? ["check"] : ["check", "--format", value]);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Equal(expected, reporter.Format);
        CheckResult result = Assert.Single(reporter.Results);
        Assert.Equal(CheckOutcome.Error, result.Outcome);
        Assert.Equal(DiagnosticCodes.ConfigInvalid, Assert.Single(result.Diagnostics).Code);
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
        var workspace = new StubWorkspace(_repo.Path) { Failure = new WorkspaceException("git ls-files failed with exit code 128") };

        var (exitCode, _, error) = RunInProcess(workspace, reporter, "check", "--local");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("cannot locate .xping.yml: git ls-files failed", error, StringComparison.Ordinal);
        CheckResult result = Assert.Single(reporter.Results);
        Assert.Equal(CheckMode.Local, result.Mode);
        Assert.Equal(DiagnosticCodes.WorkspaceUnavailable, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void ACheckThatGetsPastConfigWritesNoResultYet()
    {
        var reporter = new FakeReporter();

        var (exitCode, _, _) = RunInProcess(new StubWorkspace(_repo.Path), reporter, "check", "--format", "json");

        Assert.Equal(ExitCodes.NotImplemented, exitCode);
        Assert.Empty(reporter.Results);
    }

    [Fact]
    public void AnUnwritableOutputDoesNotAddToAnInternalError()
    {
        string path = Path.Combine(_repo.Path, "no-such-dir", "result.json");
        var workspace = new StubWorkspace(_repo.Path) { Failure = new InvalidOperationException("the real failure") };

        var (exitCode, _, error) = RunInProcess(workspace, null, "check", "--format", "json", "--output", path);

        Assert.Equal(ExitCodes.InternalError, exitCode);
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

    [Fact]
    public void AnUnwritableOutputIsReported()
    {
        _repo.Write(".xping.yml", InvalidConfig);
        string path = Path.Combine(_repo.Path, "no-such-dir", "result.json");

        var (exitCode, output, error) = RunInProcess(
            new StubWorkspace(_repo.Path), null, "check", "--format", "json", "--output", path);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Empty(output);
        Assert.Contains($"cannot write {path}", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheJsonReporterWritesWhatTheWriterWrites()
    {
        _repo.Write(".xping.yml", InvalidConfig);
        var reporter = new FakeReporter();
        RunInProcess(new StubWorkspace(_repo.Path), reporter, "check", "--format", "json");
        CheckResult result = Assert.Single(reporter.Results);

        using var output = new StringWriter();
        Assert.Empty(await JsonReporter.ToWriter(output).ReportAsync(result, TestContext.Current.CancellationToken));
        using var expected = new MemoryStream();
        CheckResultJson.Write(result, expected);

        Assert.Equal(System.Text.Encoding.UTF8.GetString(expected.ToArray()), output.ToString());
    }
}
