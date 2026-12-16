// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.IO.Compression;
using System.Text.Json.Nodes;
using Xping.Core;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests.Capture;

/// <summary>
/// Spec 080 §12: <c>xping capture</c> around <c>FakeRunner</c>, with real processes, in a
/// temporary repo. Re-runs go through a template (§11).
/// </summary>
public sealed class CaptureTests : IDisposable
{
    private const string Total = "fqn:Acme.Tests.CartTests.Total";

    private static readonly Dictionary<string, string> Quiet = new(StringComparer.Ordinal)
    {
        ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        ["DOTNET_NOLOGO"] = "1",
    };

    private readonly TempDirectory _repo = new();

    public void Dispose() => _repo.Dispose();

    // The build output beside this test assembly's: the same configuration.
    private static string RunnerDll { get; } = Path.Combine(
        RepositoryPaths.Combine("samples", "capture", "fake-runner", "bin"),
        Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!),
        "net10.0",
        "FakeRunner.dll");

    private static string RunnerHost => Path.ChangeExtension(RunnerDll, OperatingSystem.IsWindows() ? ".exe" : null);

    private string Scenario(string name) =>
        _repo.Write(name + ".json", File.ReadAllText(RepositoryPaths.Combine("samples", "capture", "scenarios", name + ".json")));

    private async Task InitAsync(bool template = true)
    {
        string config = "schemaVersion: \"1.0\"\nresults:\n  - \"TestResults/*.xml\"\n";
        if (template)
            config += $"capture:\n  rerunCommand: 'dotnet \"{RunnerDll}\" --scenario \"{Path.Combine(_repo.Path, "scenario.json")}\" --only {{fqn}} --results {{results}}'\n";
        _repo.Write(".xping.yml", config);
        _repo.Write(".gitignore", "*.runs\nTestResults/\n");
        await XpingProcess.GitAsync(_repo.Path, "init", "-q", "-b", "main");
        await XpingProcess.GitAsync(_repo.Path, "-c", "user.email=t@example.com", "-c", "user.name=t", "add", "-A");
        await XpingProcess.GitAsync(_repo.Path, "-c", "user.email=t@example.com", "-c", "user.name=t", "commit", "-qm", "init");
    }

    // The scenario goes to scenario.json, the path the template names.
    private async Task<(int ExitCode, string Output, string Error)> CaptureAsync(string scenario, params string[] options)
    {
        File.Copy(RepositoryPaths.Combine("samples", "capture", "scenarios", scenario + ".json"), Path.Combine(_repo.Path, "scenario.json"), overwrite: true);
        await InitAsync();
        return await XpingProcess.RunAsync(
            _repo.Path, Quiet, ["capture", .. options, "--", "dotnet", RunnerDll, "--scenario", Path.Combine(_repo.Path, "scenario.json")]);
    }

    private string GroupPath => Assert.Single(Directory.GetDirectories(Path.Combine(_repo.Path, ".xping", "capture")));

    private JsonNode Summary => JsonNode.Parse(File.ReadAllText(Path.Combine(GroupPath, "summary.json")))!;

    private TestSession[] Sessions() =>
    [
        .. Directory.GetFiles(GroupPath, "session-*.json.gz").Order(StringComparer.Ordinal).Select(path =>
        {
            using FileStream file = File.OpenRead(path);
            using GZipStream gzip = new(file, CompressionMode.Decompress);
            using StreamReader reader = new(gzip);
            return SessionDocument.Read(reader.ReadToEnd()).Session;
        }),
    ];

    [Fact]
    public async Task AFirstRunOnlyFailureGivesTwoAttemptSessions()
    {
        var (exitCode, _, error) = await CaptureAsync("fail-first-run-only");

        Assert.True(exitCode == 1, error);
        TestSession[] sessions = Sessions();
        Assert.Equal(3, sessions.Length);
        TestExecution[] total = [.. sessions.SelectMany(s => s.Executions).Where(e => e.Identity.Key == Total)];
        Assert.Equal(
            [(TestOutcome.Failed, AttemptOrigin.Initial), (TestOutcome.Passed, AttemptOrigin.XpingRerun), (TestOutcome.Passed, AttemptOrigin.XpingRerun)],
            total.OrderBy(e => e.Attempt.Number).Select(e => (e.Outcome, e.Attempt.Origin)));
        Assert.Equal("complete", Summary["state"]!.GetValue<string>());
    }

    [Fact]
    public async Task AnAlwaysFailingTestGivesThreeFailuresWithOneSignature()
    {
        var (exitCode, _, error) = await CaptureAsync("fail-always");

        Assert.True(exitCode == 1, error);
        TestExecution[] total = [.. Sessions().SelectMany(s => s.Executions).Where(e => e.Identity.Key == Total)];
        Assert.Equal(3, total.Length);
        Assert.All(total, e => Assert.Equal(TestOutcome.Failed, e.Outcome));
        Assert.Single(total.Select(e => e.Failure?.Signature?.Hash).Distinct());
        Assert.NotNull(total[0].Failure?.Signature);
    }

    [Fact]
    public async Task AnUnknownRunnerRunsOnceWithXPD048()
    {
        _ = Scenario("fail-always");
        await InitAsync(template: false);

        var (exitCode, output, error) = await XpingProcess.RunAsync(
            _repo.Path, Quiet, "capture", "--", RunnerHost, "--scenario", Path.Combine(_repo.Path, "fail-always.json"));

        Assert.True(exitCode == 1, error);
        Assert.Contains("can't re-run failed tests: 'FakeRunner' is not a test runner Xping knows", error, StringComparison.Ordinal);
        Assert.Contains("FakeRunner run 1:", output, StringComparison.Ordinal);
        Assert.DoesNotContain("FakeRunner run 2:", output, StringComparison.Ordinal);
        Assert.Single(Sessions());
    }

    [Fact]
    public async Task CapsAreRespected()
    {
        var (exitCode, _, error) = await CaptureAsync("twelve-failures", "--max-tests", "10", "--reruns", "1");

        Assert.True(exitCode == 1, error);
        Assert.Contains("2 failed tests got no re-run in some attempt: testCap 2", error, StringComparison.Ordinal);
        Assert.Equal(10, Summary["rerun"]!["selectedTests"]!.GetValue<int>());
        JsonArray notReRun = Summary["rerun"]!["notReRun"]!.AsArray();
        Assert.Equal(["testCap", "testCap"], notReRun.Select(n => n!["reason"]!.GetValue<string>()));
        Assert.Equal(["fqn:Acme.Tests.ManyTests.Fails11", "fqn:Acme.Tests.ManyTests.Fails12"], notReRun.Select(n => n!["key"]!.GetValue<string>()));
    }

    [Fact]
    public async Task OutputPassesThroughUnchanged()
    {
        string alone = Scenario("exit-5");
        var (_, expected, _) = await XpingProcess.CommandAsync(_repo.Path, Quiet, ["dotnet", RunnerDll, "--scenario", alone]);

        var (_, output, _) = await CaptureAsync("exit-5");

        Assert.Equal(expected, output);
    }

    [Fact]
    public async Task ExitCodesPassThrough()
    {
        var (exit5, _, _) = await CaptureAsync("exit-5");
        Assert.Equal(5, exit5);

        var (missing, _, missingError) = await XpingProcess.RunAsync(_repo.Path, Quiet, "capture", "--", "xping-no-such-program");
        Assert.Equal(ExitCodes.CommandNotFound, missing);
        Assert.Contains("xping-no-such-program: not found on PATH", missingError, StringComparison.Ordinal);

        var (usage, _, _) = await XpingProcess.RunAsync(_repo.Path, Quiet, "capture", "dotnet", "test");
        Assert.Equal(ExitCodes.UsageError, usage);

        if (OperatingSystem.IsWindows())
            return;

        string plain = _repo.Write("not-executable.sh", "#!/bin/sh\nexit 0\n");
        File.SetUnixFileMode(plain, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var (notExecutable, _, _) = await XpingProcess.RunAsync(_repo.Path, Quiet, "capture", "--", "./not-executable.sh");
        Assert.Equal(ExitCodes.CommandNotExecutable, notExecutable);

        var (killed, _, _) = await CaptureAsync("sigterm");
        Assert.Equal(143, killed);
    }

    [Fact]
    public async Task CheckReadsTheCaptureGroup()
    {
        _ = await CaptureAsync("fail-first-run-only");

        var (_, output, error) = await XpingProcess.RunAsync(_repo.Path, Quiet, "check", "--local", "--base", "HEAD", "--format", "json");

        JsonNode finding = Assert.Single(JsonNode.Parse(output)!["findings"]!.AsArray(), f => f!["ruleId"]!.GetValue<string>() == "XP005")!;
        JsonNode verdict = Assert.Single(finding["evidence"]!.AsArray(), e => e!["kind"]!.GetValue<string>() == "triageVerdict")!;
        Assert.True(verdict["data"]!["verdict"]!.GetValue<string>() == "orderDependent", error);
        Assert.Equal("capture", verdict["data"]!["source"]!.GetValue<string>());
    }
}
