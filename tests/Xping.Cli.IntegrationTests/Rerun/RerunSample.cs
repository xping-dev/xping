// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rerun;
using Xping.Evidence;
using Xping.Evidence.JUnit;
using Xping.Evidence.Trx;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests.Rerun;

/// <summary>
/// The sample project of Spec 081 §12, built and run once with real processes. Its packages are
/// the repository's own, so nothing is downloaded.
/// </summary>
public sealed class RerunSample : IAsyncLifetime
{
    private static readonly Dictionary<string, string> Environment = new(StringComparer.Ordinal)
    {
        // A build server or node left running would hold the redirected output open.
        ["MSBUILDDISABLENODEREUSE"] = "1",
        ["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0",
        ["UseSharedCompilation"] = "false",

        // No network.
        ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        ["TESTINGPLATFORM_TELEMETRY_OPTOUT"] = "1",
        ["DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE"] = "1",
        ["DOTNET_NOLOGO"] = "1",
    };

    private readonly TempDirectory _temp = new();

    /// <summary>The executions of the first run.</summary>
    public IReadOnlyList<TestExecution> FirstRun { get; private set; } = [];

    public async ValueTask InitializeAsync()
    {
        string[] command = Command();
        var (exitCode, output, error) = await RunAsync(command);
        FirstRun = await ImportAsync(command[^1]);

        Assert.True(exitCode == 2 && FirstRun.Count > 0, $"exit {exitCode}\n{output}\n{error}");
    }

    public ValueTask DisposeAsync()
    {
        _temp.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>Plans the re-run of a test, and runs it.</summary>
    /// <param name="test">The test.</param>
    /// <returns>Each invocation in plan order, its exit code and what its result files hold.</returns>
    internal async Task<IReadOnlyList<RerunResult>> RerunAsync(TestExecution test)
    {
        string results = Path.Combine(_temp.Path, Guid.NewGuid().ToString("N"));
        RerunPlan plan = RerunPlanner.Plan(new RerunRequest(
            Command(),
            [RerunTest.From(test)],
            results,
            "",
            DotnetTestModes.FromGlobalJson(await File.ReadAllTextAsync(RepositoryPaths.Combine("global.json"))),
            null));

        List<RerunResult> ran = [];
        foreach (RerunInvocation invocation in plan.Invocations)
        {
            var (exitCode, output, error) = await RunAsync(invocation.Argv);
            ran.Add(new RerunResult(
                invocation, exitCode, output + error, await ImportAsync(invocation.ResultsDirectory!)));
        }

        return ran;
    }

    private string[] Command() =>
    [
        "dotnet", "test", "--project", "samples/rerun/xunit-v3", "--report-xunit-junit",
        "--results-directory", Path.Combine(_temp.Path, "first"),
    ];

    private static Task<(int ExitCode, string Output, string Error)> RunAsync(IReadOnlyList<string> argv) =>
        XpingProcess.CommandAsync(RepositoryPaths.Root, Environment, argv);

    private static async Task<IReadOnlyList<TestExecution>> ImportAsync(string directory)
    {
        if (!Directory.Exists(directory))
            return [];

        ImportContext context = new(
            null,
            new SessionEnvironment { Key = "test", KeySource = EnvironmentKeySource.Override },
            RepositoryPaths.Root,
            TimeProvider.System);
        List<TestExecution> executions = [];
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            IEvidenceImporter importer = Path.GetExtension(file) == ".trx"
                ? new TrxImporter("0.0.0-test")
                : new JUnitImporter("0.0.0-test");
            ImportResult result = await importer.ImportAsync(file, context, TestContext.Current.CancellationToken);
            Assert.False(result.HasErrors, string.Join('\n', result.Diagnostics));
            executions.AddRange(result.Sessions.SelectMany(s => s.Executions));
        }

        return executions;
    }
}

/// <summary>One invocation that ran.</summary>
internal sealed record RerunResult(
    RerunInvocation Invocation, int ExitCode, string Output, IReadOnlyList<TestExecution> Executions);
