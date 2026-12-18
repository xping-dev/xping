// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.IO.Compression;
using System.Text.Json.Nodes;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests.Capture;

/// <summary>
/// Spec 080 phase 3: <c>capture -- dotnet test</c> on Spec 081's <c>samples/rerun/xunit-v3</c>,
/// copied into a temporary repo with the repository's package versions, so nothing is downloaded.
/// </summary>
public sealed class CaptureDotnetTests : IDisposable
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

    private readonly TempDirectory _repo = new();

    public void Dispose() => _repo.Dispose();

    private async Task CreateRepoAsync()
    {
        foreach (string file in (string[])["global.json", "Directory.Packages.props"])
            File.Copy(RepositoryPaths.Combine(file), Path.Combine(_repo.Path, file));
        foreach (string file in (string[])["Directory.Build.props", "Directory.Build.targets"])
            File.Copy(RepositoryPaths.Combine("samples", "rerun", file), Path.Combine(_repo.Path, file));
        string project = Directory.CreateDirectory(Path.Combine(_repo.Path, "tests", "shop")).FullName;
        foreach (string file in Directory.GetFiles(RepositoryPaths.Combine("samples", "rerun", "xunit-v3"), "*.cs*"))
            File.Copy(file, Path.Combine(project, Path.GetFileName(file)));

        _repo.Write(".xping.yml", "schemaVersion: \"1.0\"\nresults:\n  - \"TestResults/**/*.xml\"\n");
        _repo.Write(".gitignore", "bin/\nobj/\nTestResults/\n");
        await XpingProcess.GitAsync(_repo.Path, "init", "-q", "-b", "main");
        await XpingProcess.GitAsync(_repo.Path, "-c", "user.email=t@example.com", "-c", "user.name=t", "add", "-A");
        await XpingProcess.GitAsync(_repo.Path, "-c", "user.email=t@example.com", "-c", "user.name=t", "commit", "-qm", "init");
    }

    [Fact]
    public async Task ADotnetTestFailureIsReRunByMethod()
    {
        await CreateRepoAsync();

        var (exitCode, output, error) = await XpingProcess.RunAsync(
            _repo.Path,
            Environment,
            "capture", "--", "dotnet", "test", "--project", "tests/shop", "--report-xunit-junit", "--results-directory", "TestResults");

        // MTP's "some tests failed", passed through.
        Assert.True(exitCode == 2, $"exit {exitCode}\n{output}\n{error}");
        string group = Assert.Single(Directory.GetDirectories(Path.Combine(_repo.Path, ".xping", "capture")));
        JsonNode summary = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(group, "summary.json"), TestContext.Current.CancellationToken))!;
        Assert.True(summary["state"]!.GetValue<string>() == "complete", error);
        Assert.Equal("dotnetTestMtp", summary["rerun"]!["runner"]!.GetValue<string>());
        Assert.Empty(summary["rerun"]!["notReRun"]!.AsArray());
        Assert.All(
            summary["rerun"]!["attempts"]!.AsArray().SelectMany(a => a!["invocations"]!.AsArray()),
            i => Assert.Equal("method", i!["scope"]!.GetValue<string>()));

        TestExecution[] executions = [.. Sessions(group).SelectMany(s => s.Executions)];
        string[] failedFirst =
        [
            .. executions.Where(e => e.Attempt.Origin != AttemptOrigin.XpingRerun && e.Outcome == TestOutcome.Failed)
                .Select(e => e.Identity.Key).Order(StringComparer.Ordinal),
        ];
        Assert.Equal(3, failedFirst.Length);

        // Each failure ran twice more and failed the same way; Rounds' passing case ran with its
        // method but was dropped: only selected keys are kept.
        TestExecution[] reruns = [.. executions.Where(e => e.Attempt.Origin == AttemptOrigin.XpingRerun)];
        Assert.Equal(failedFirst, reruns.Select(e => e.Identity.Key).Distinct().Order(StringComparer.Ordinal));
        foreach (IGrouping<string, TestExecution> test in executions.Where(e => failedFirst.Contains(e.Identity.Key)).GroupBy(e => e.Identity.Key))
        {
            Assert.Equal([1, 2, 3], test.Select(e => e.Attempt.Number).Order());
            Assert.All(test, e => Assert.Equal(TestOutcome.Failed, e.Outcome));
            Assert.Single(test.Select(e => e.Failure?.Signature?.Hash).Distinct());
        }
    }

    private static TestSession[] Sessions(string group) =>
    [
        .. Directory.GetFiles(group, "session-*.json.gz").Select(path =>
        {
            using FileStream file = File.OpenRead(path);
            using GZipStream gzip = new(file, CompressionMode.Decompress);
            using StreamReader reader = new(gzip);
            return SessionDocument.Read(reader.ReadToEnd()).Session;
        }),
    ];
}
