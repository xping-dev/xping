// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xping.Cli.Commands;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Reporters;
using Xping.Reporters.Json;
using Xping.Testing;
using Xping.Testing.Cli;

namespace Xping.Cli.IntegrationTests.Summary;

/// <summary>
/// No value Xping prints can carry a live CI log command (Spec 036 §8): not on stderr, which goes
/// through one printer, and not in JSON on stdout, which escapes runs of <c>#</c>.
/// </summary>
public sealed partial class LogCommandTests : IDisposable
{
    private const string SetVariable = "##vso[task.setvariable variable=X]1";

    private readonly TempDirectory _repo = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task JsonOnStdoutHoldsNoLogCommand()
    {
        const string name = "##vso[task.setvariable variable=X]true";
        CheckResult golden = Golden("problem2-hollowed");
        ReportedFinding finding = golden.Findings[0];
        var subject = (ReportedTestSubject)finding.Subject!;
        CheckResult result = golden with { Findings = [finding with { Subject = subject with { Name = name } }, .. golden.Findings.Skip(1)] };
        (CliContext context, StringWriter output, _) = Context();

        await ResultReporting.ReportAsync(
            context, ReportFormat.Json, null, result, MessageScrubber.PatternsOnly, writeStderr: false, TestContext.Current.CancellationToken);

        string json = output.ToString();
        Assert.DoesNotContain("##", json, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(json);
        Assert.Equal(name, document.RootElement.GetProperty("findings")[0].GetProperty("subject").GetProperty("name").GetString());
    }

    [Fact]
    public void StderrDiagnosticsAreMadePrintable()
    {
        // A config key, printed by RepoConfig as it loads.
        _repo.Write(".xping.yml", $"version: 1\n\"{SetVariable}\": 1\n");
        (CliContext context, _, StringWriter error) = Context();
        RepoConfig.TryLoad(context, out _);

        // A result file's name in an XPD diagnostic.
        RepoConfig.WriteDiagnostics(context, [DiagnosticCodes.Create(DiagnosticCodes.InputUnreadable, "cannot read it", "::error::x.xml")]);

        // A verbose log line.
        var options = new GlobalOptions { Verbose = true };
        using (var provider = new VerboseLoggerProvider(new ConsoleIO(TextWriter.Null, error, TextReader.Null, Terminals.All(false)), options))
        {
            ILogger logger = provider.CreateLogger("Xping.Cli.Test");
            LogName(logger, SetVariable);
        }

        // An internal error whose message holds a newline then a command, with its stack trace.
        using var internalError = new StringWriter();
        var workspace = new StubWorkspace(_repo.Path) { Failure = new InvalidOperationException("boom\n::error::x\n" + SetVariable) };
        int exitCode = TestCli.Run(
            ["check", "--verbose", "--format", "json"], TextWriter.Null, internalError, configureServices: services => services.AddSingleton<IWorkspace>(workspace));
        Assert.Equal(ExitCodes.InternalError, exitCode);

        string stderr = error.ToString() + internalError.ToString();
        Assert.Contains("##vso?task.setvariable", stderr, StringComparison.Ordinal);
        Assert.Contains("?:error::x.xml: cannot read it", stderr, StringComparison.Ordinal);
        Assert.Contains("xping: internal error: boom?::error::x?##vso?task", stderr, StringComparison.Ordinal);
        AssertNoLiveCommand(stderr);
    }

    private static void AssertNoLiveCommand(string text)
    {
        Assert.DoesNotContain("##vso[", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("##[", text, StringComparison.Ordinal);
        foreach (string line in text.ReplaceLineEndings("\n").Split('\n'))
            Assert.False(line.TrimStart().StartsWith("::", StringComparison.Ordinal), $"A line starts a command: {line}");
    }

    private (CliContext Context, StringWriter Output, StringWriter Error) Context()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        ServiceProvider services = new ServiceCollection()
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
        return (context, output, error);
    }

    private static CheckResult Golden(string name)
    {
        using FileStream stream = File.OpenRead(RepositoryPaths.Combine("samples", "check-results", name + ".json"));
        return CheckResultReader.Read(stream).Result!;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Name}")]
    private static partial void LogName(ILogger logger, string name);
}
