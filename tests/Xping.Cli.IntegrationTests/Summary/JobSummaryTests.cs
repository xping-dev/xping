// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xping.Cli.Commands;
using Xping.Cli.Comments;
using Xping.Cli.Hosting;
using Xping.Cli.Summary;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Providers;
using Xping.Providers.AzureDevOps;
using Xping.Providers.Comments;
using Xping.Providers.GitHub;
using Xping.Providers.GitLab;
using Xping.Providers.Summary;
using Xping.Reporters;
using Xping.Reporters.Json;
using Xping.Reporters.Summary;
using Xping.Reporters.Text;
using Xping.Testing;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.IntegrationTests.Summary;

/// <summary>
/// Writing the CI summary and the job-log section (Spec 036 §3, §5.1, §7.1, §9), in the order
/// Spec 038's posting stage runs them: the comment, the summary, then the <c>--format</c> reporter
/// and the log section.
/// </summary>
public sealed class JobSummaryTests : IDisposable
{
    private const string Token = "test-api-token-value";

    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory _temp = new();
    private readonly FakeVcsProvider _client = new();

    public void Dispose() => _temp.Dispose();

    // ---- GitHub ----

    [Theory]
    [InlineData("Earlier step.\n")]
    [InlineData("Earlier step.")]
    [InlineData("Earlier step.\n\n")]
    public async Task GitHubAppendsToTheStepSummary(string earlier)
    {
        string path = _temp.Write("step_summary", earlier);
        CheckResult result = Golden("problem2-hollowed");

        Posted posted = await PostAsync(GitHub(path), result);

        Assert.DoesNotContain(posted.Final.Diagnostics, d => d.Code == DiagnosticCodes.SummaryNotWritten);
        Assert.Equal("Earlier step.\n\n" + SummaryReport.Render(result, SessionCiProvider.GitHub), await ReadAsync(path));
    }

    [Fact]
    public async Task GitHubCreatesAMissingStepSummary()
    {
        string path = Path.Combine(_temp.Path, "step_summary");
        CheckResult result = Golden("problem2-hollowed");

        await PostAsync(GitHub(path), result);

        Assert.Equal(SummaryReport.Render(result, SessionCiProvider.GitHub), await ReadAsync(path));
    }

    [Fact]
    public async Task ACleanSummaryIsWrittenOnGitHub()
    {
        string path = Path.Combine(_temp.Path, "step_summary");

        await PostAsync(GitHub(path), Clean());

        Assert.Contains("Xping: no findings", await ReadAsync(path), StringComparison.Ordinal);
    }

    // ---- Azure DevOps ----

    [Fact]
    public async Task AzureDevOpsWritesTheCommandOnStdout()
    {
        CheckResult result = Clean();

        Posted posted = await PostAsync(AzureDevOps(), result, ReportFormat.Text);

        string summary = AzureSummaryPath();
        Assert.Equal(SummaryReport.Render(result, SessionCiProvider.AzureDevOps), await ReadAsync(summary));
        Assert.StartsWith($"##vso[task.uploadsummary]{summary}{Environment.NewLine}", posted.Stdout, StringComparison.Ordinal);
        Assert.Empty(posted.Stderr);
        Assert.False(File.Exists($"{summary}.{Environment.ProcessId}.tmp"));
    }

    [Fact]
    public async Task AzureDevOpsWritesTheCommandOnStderrWithJson()
    {
        Posted posted = await PostAsync(AzureDevOps(), Golden("problem2-hollowed"), ReportFormat.Json);

        using JsonDocument document = JsonDocument.Parse(posted.Stdout);
        Assert.Equal("block", document.RootElement.GetProperty("outcome").GetString());
        Assert.Contains($"##vso[task.uploadsummary]{AzureSummaryPath()}{Environment.NewLine}", posted.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AzureDevOpsSendsItsCommandToStderrWithSarif()
    {
        Posted posted = await PostAsync(AzureDevOps(), Golden("problem2-hollowed"), ReportFormat.Sarif);

        using JsonDocument document = JsonDocument.Parse(posted.Stdout);
        Assert.Equal("2.1.0", document.RootElement.GetProperty("version").GetString());
        Assert.Contains($"##vso[task.uploadsummary]{AzureSummaryPath()}{Environment.NewLine}", posted.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AzureDevOpsWithJsonToAFileWritesTheCommandOnStdout()
    {
        string output = Path.Combine(_temp.Path, "result.json");

        Posted posted = await PostAsync(AzureDevOps(), Clean(), ReportFormat.Json, output);

        Assert.StartsWith("##vso[task.uploadsummary]", posted.Stdout, StringComparison.Ordinal);
        Assert.Empty(posted.Stderr);
    }

    // ---- GitLab ----

    [Fact]
    public async Task GitLabWritesTheCodeQualityFile()
    {
        CheckResult result = Golden("problem2-hollowed");

        Posted posted = await PostAsync(GitLab(), result);

        Assert.Equal(CodeQuality(result), await ReadAsync(CodeQualityPath()));
        Assert.DoesNotContain(posted.Final.Diagnostics, d => d.Code == DiagnosticCodes.SummaryNotWritten);
    }

    [Fact]
    public async Task AnErrorResultWritesNoCodeQualityFile()
    {
        Posted posted = await PostAsync(GitLab(), Golden("error-config"));

        Assert.False(File.Exists(CodeQualityPath()));
        Assert.DoesNotContain(posted.Final.Diagnostics, d => d.Code == DiagnosticCodes.SummaryNotWritten);
    }

    [Fact]
    public async Task ACleanResultWritesAnEmptyArray()
    {
        await PostAsync(GitLab(), Clean());

        Assert.Equal("[]\n", await ReadAsync(CodeQualityPath()));
    }

    [Fact]
    public async Task APushRunWritesNoCodeQualityFile()
    {
        CheckResult push = Golden("problem2-hollowed");
        push = push with { Inputs = push.Inputs with { PullRequest = null } };

        Posted posted = await PostAsync(
            FakeEnvironment.Fixture("gitlab", "push-default").With(("CI_PROJECT_DIR", _temp.Path)), push);

        Assert.False(File.Exists(CodeQualityPath()));
        Assert.DoesNotContain(posted.Final.Diagnostics, d => d.Code == DiagnosticCodes.SummaryNotWritten);
    }

    [Fact]
    public async Task AGitLabForkMrWritesTheReportAndNoComment()
    {
        FakeEnvironment env = FakeEnvironment.Fixture("gitlab", "mr-fork").With(("CI_PROJECT_DIR", _temp.Path));
        string output = Path.Combine(_temp.Path, "report.txt");

        Posted posted = await PostAsync(env, Golden("problem2-hollowed"), ReportFormat.Text, output, comment: true);

        Assert.True(File.Exists(CodeQualityPath()));
        Assert.Contains("section_start:", posted.Stdout, StringComparison.Ordinal);
        Assert.Empty(_client.Calls);
        Assert.DoesNotContain(posted.Final.Diagnostics, d => d.Code == DiagnosticCodes.CommentNotPosted);
    }

    // ---- The log section ----

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task TheLogSectionNeedsOutput(string provider)
    {
        Posted posted = await PostAsync(EnvFor(provider), Golden("problem2-hollowed"), ReportFormat.Text);

        Assert.DoesNotContain("::group::", posted.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("section_start", posted.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("##[group]", posted.Stdout, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task WithOutputEveryProviderWritesTheLogSection(string provider)
    {
        string output = Path.Combine(_temp.Path, "report.json");

        Posted posted = await PostAsync(EnvFor(provider), Golden("problem2-hollowed"), ReportFormat.Json, output);

        string expected = provider switch
        {
            "github" => "::group::Xping report: blocked, ",
            "gitlab" => "section_start:" + Now.ToUnixTimeSeconds() + ":xping_report[collapsed=true]",
            _ => "##[group]Xping report: blocked, ",
        };
        Assert.Contains(expected, posted.Stdout, StringComparison.Ordinal);
        Assert.True(File.Exists(output));
    }

    [Fact]
    public async Task TheLogSectionComesAfterTheFormatReporter()
    {
        string output = Path.Combine(_temp.Path, "report.txt");
        string path = Path.Combine(_temp.Path, "step_summary");

        Posted posted = await PostAsync(GitHub(path), Golden("problem2-hollowed"), ReportFormat.Text, output);

        // The section is the final result's: the posting stage is in its timing, as in the file.
        Assert.Contains("(posting 900.0 s).\n::endgroup::\n", posted.Stdout, StringComparison.Ordinal);
        Assert.Contains("(posting 900.0 s).", await ReadAsync(output), StringComparison.Ordinal);
        Assert.DoesNotContain("posting", await ReadAsync(path), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLogSectionIsSkippedWhenTheOutputFails()
    {
        string blocker = _temp.Write("blocker", "a file, not a directory");

        Posted posted = await PostAsync(
            GitHub(Path.Combine(_temp.Path, "step_summary")), Golden("problem2-hollowed"), ReportFormat.Text, Path.Combine(blocker, "report.txt"));

        Assert.Equal(ExitCodes.InputError, posted.ExitCode);
        Assert.Contains("cannot write", posted.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("::group::", posted.Stdout, StringComparison.Ordinal);
    }

    // ---- Failures ----

    [Fact]
    public async Task AnUnwritableSummaryIsXPD051AndKeepsTheExitCode()
    {
        // A directory that can't be created: its parent is a file. Works the same as root and on Windows,
        // where a read-only directory doesn't stop a write.
        string blocker = _temp.Write("blocker", "a file, not a directory");
        FakeEnvironment env = FakeEnvironment.Fixture("azure-devops", "pr").With(("AGENT_TEMPDIRECTORY", blocker));
        CheckResult result = Golden("problem2-hollowed");
        Assert.Equal(ExitCodes.Blocked, result.ExitCode);

        Posted posted = await PostAsync(env, result, ReportFormat.Json);

        Assert.Equal(ExitCodes.Blocked, posted.ExitCode);
        using JsonDocument document = JsonDocument.Parse(posted.Stdout);
        JsonElement xpd051 = Assert.Single(
            document.RootElement.GetProperty("diagnostics").EnumerateArray(),
            d => d.GetProperty("code").GetString() == DiagnosticCodes.SummaryNotWritten);
        Assert.Equal("warning", xpd051.GetProperty("severity").GetString());
        Assert.StartsWith("CI summary not written to ", xpd051.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(ExitCodes.Blocked, document.RootElement.GetProperty("exitCode").GetInt32());
        Assert.DoesNotContain("##vso[task.uploadsummary]", posted.Stderr, StringComparison.Ordinal);
        Assert.Contains("CI summary not written to ", posted.Stderr, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("github", "GITHUB_STEP_SUMMARY")]
    [InlineData("azure-devops", "AGENT_TEMPDIRECTORY")]
    [InlineData("gitlab", "CI_PROJECT_DIR")]
    public async Task AMissingVariableIsXPD051(string provider, string variable)
    {
        Posted posted = await PostAsync(EnvFor(provider).With((variable, null)), Golden("problem2-hollowed"));

        Diagnostic xpd051 = Assert.Single(posted.Final.Diagnostics, d => d.Code == DiagnosticCodes.SummaryNotWritten);
        Assert.Equal($"CI summary not written: {variable} is not set.", xpd051.Message);
        Assert.Equal(ExitCodes.Blocked, posted.ExitCode);
    }

    [Theory]
    [InlineData(SummaryVariableProblem.NotAbsolute, "CI summary not written: V is not an absolute path.")]
    [InlineData(SummaryVariableProblem.UnusableCharacter, "CI summary not written: V holds a character the summary can't use.")]
    public void TheMessageSaysWhatIsWrongWithTheVariable(SummaryVariableProblem problem, string message) =>
        Assert.Equal(message, JobSummaryReporter.Message(new NoSummaryTarget("V", problem)));

    [Fact]
    public async Task TheSummaryShowsTheCommentsXPD050()
    {
        _client.Fail("create", new VcsCallFailure(VcsFailureKind.Forbidden, "Creating the GitHub comment returned HTTP 403", 403, null));
        string path = Path.Combine(_temp.Path, "step_summary");

        Posted posted = await PostAsync(GitHub(path).With(("GITHUB_TOKEN", Token)), Golden("problem2-hollowed"), comment: true);

        Assert.Contains(posted.Final.Diagnostics, d => d.Code == DiagnosticCodes.CommentNotPosted);
        Assert.Contains("The PR comment was not posted", await ReadAsync(path), StringComparison.Ordinal);
    }

    // ---- When it doesn't run ----

    [Fact]
    public async Task LocalModeWritesNoSummary()
    {
        string path = Path.Combine(_temp.Path, "step_summary");

        Posted posted = await PostAsync(GitHub(path), Golden("problem2-hollowed") with { Mode = CheckMode.Local });

        Assert.False(File.Exists(path));
        Assert.DoesNotContain(posted.Final.Diagnostics, d => d.Code == DiagnosticCodes.SummaryNotWritten);
    }

    [Fact]
    public async Task LocalModeWritesNoLogSection()
    {
        string output = Path.Combine(_temp.Path, "report.txt");

        Posted posted = await PostAsync(
            GitHub(Path.Combine(_temp.Path, "step_summary")), Golden("problem2-hollowed") with { Mode = CheckMode.Local }, ReportFormat.Text, output);

        Assert.DoesNotContain("::group::", posted.Stdout, StringComparison.Ordinal);
        Assert.True(File.Exists(output));
    }

    [Fact]
    public async Task NoContextWritesNoSummary()
    {
        string output = Path.Combine(_temp.Path, "report.txt");

        Posted posted = await PostAsync(new FakeEnvironment(), Golden("problem2-hollowed"), ReportFormat.Text, output);

        Assert.Equal([Path.GetFileName(output)], Directory.GetFiles(_temp.Path).Select(Path.GetFileName));
        Assert.Empty(posted.Stdout);
    }

    public static TheoryData<string> Providers() => ["github", "gitlab", "azure-devops"];

    // ---- Helpers ----

    private FakeEnvironment EnvFor(string provider) => provider switch
    {
        "github" => GitHub(Path.Combine(_temp.Path, "step_summary")),
        "gitlab" => GitLab(),
        _ => AzureDevOps(),
    };

    private static FakeEnvironment GitHub(string summary) =>
        FakeEnvironment.Fixture("github", "pr-same-repo").With(("GITHUB_STEP_SUMMARY", summary));

    private FakeEnvironment AzureDevOps() =>
        FakeEnvironment.Fixture("azure-devops", "pr").With(("AGENT_TEMPDIRECTORY", _temp.Path));

    private FakeEnvironment GitLab() =>
        FakeEnvironment.Fixture("gitlab", "mr").With(("CI_PROJECT_DIR", _temp.Path));

    private string AzureSummaryPath() =>
        Path.Join(_temp.Path, "xping", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), AzureDevOpsAdapter.SummaryFileName);

    private static Task<string> ReadAsync(string path) => File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);

    private string CodeQualityPath() => Path.Join(_temp.Path, GitLabAdapter.CodeQualityFileName);

    private static string CodeQuality(CheckResult result)
    {
        using var stream = new MemoryStream();
        CodeQualityReport.Write(result, stream);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Spec 038's posting stage, in its order, then the <c>--format</c> reporter and the log section.</summary>
    private async Task<Posted> PostAsync(
        FakeEnvironment env, CheckResult result, ReportFormat format = ReportFormat.Text, string? outputPath = null, bool comment = false)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using ServiceProvider services = new ServiceCollection()
            .AddLogging()
            .AddXpingCliServices(stdout, stderr, TextReader.Null, Terminals.All(false))
            .AddSingleton<IWorkspace>(new StubWorkspace(_temp.Path))
            .BuildServiceProvider();
        var context = new CliContext(
            stdout,
            stderr,
            services.GetRequiredService<IWorkspace>(),
            services.GetRequiredService<IReporterFactory>(),
            TimeProvider.System,
            services.GetRequiredService<ProviderContextSource>());
        MessageScrubber scrubber = MessageScrubber.PatternsOnly;

        ProviderResolution resolution = Resolve(env);
        List<Diagnostic> posting = [];
        if (resolution is { Context: { } provider, Adapter: { } adapter })
        {
            if (comment)
            {
                var commentReporter = new PrCommentReporter(
                    provider, resolution.Secrets, _client, new CommentPublisher(new FakeTimeProvider()), scrubber);
                posting.AddRange(await commentReporter.ReportAsync(result, cancellationToken));
            }

            var summary = new JobSummaryReporter(
                adapter.ReadSummaryTarget(env, Environment.ProcessId),
                provider.Provider,
                stdout,
                stderr,
                JobSummaryReporter.StdoutCarriesDocument(format, outputPath),
                scrubber);
            posting.AddRange(await summary.ReportAsync(result with { Diagnostics = [.. result.Diagnostics, .. posting] }, cancellationToken));
        }

        // The final result: every diagnostic, and the posting stage in its timing.
        CheckResult final = result with
        {
            Diagnostics = [.. result.Diagnostics, .. posting],
            Timing = new CheckTiming(Now, 1_000_000, [new StageTiming("startup", 1000), new StageTiming("posting", 900_000)]),
        };
        var logSection = new LogSectionWriter(resolution.Context, outputPath, stdout, ReportGlyphs.Unicode, new FakeTimeProvider(Now));
        int exitCode = await ResultReporting.ReportAsync(
            context, format, outputPath, final, scrubber, writeStderr: true, cancellationToken, logSection);
        return new Posted(exitCode, stdout.ToString(), stderr.ToString(), final);
    }

    private static ProviderResolution Resolve(FakeEnvironment environment)
    {
        using var source = new ProviderContextSource(
            environment, [new GitHubAdapter(), new GitLabAdapter(), new AzureDevOpsAdapter()], NullLogger<ProviderContextSource>.Instance);
        return source.Resolve(ProviderChoice.Auto);
    }

    private static CheckResult Golden(string name)
    {
        using FileStream stream = File.OpenRead(RepositoryPaths.Combine("samples", "check-results", name + ".json"));
        return CheckResultReader.Read(stream).Result!;
    }

    // Nothing to show: a pass.
    private static CheckResult Clean() => Golden("problem2-hollowed") with
    {
        Outcome = CheckOutcome.Pass,
        ExitCode = ExitCodes.Success,
        Findings = [],
        Suppressed = [],
        Diagnostics = [],
    };

    private sealed record Posted(int ExitCode, string Stdout, string Stderr, CheckResult Final);
}
