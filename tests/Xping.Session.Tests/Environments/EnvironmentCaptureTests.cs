// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;
using Xping.Session.Serialization;
using Xping.Testing;

namespace Xping.Session.Tests.Environments;

public sealed class EnvironmentCaptureTests
{
    // Spec 024 §10: the fixtures' expected environments assume these host facts.
    private static readonly HostFacts Host = new(RunnerOs.Linux, RunnerArch.X64, 4);

    public static TheoryData<string, string> EnvironmentFixtures() => [.. FixtureFiles()];

    [Theory]
    [MemberData(nameof(EnvironmentFixtures))]
    public void EveryProviderFixtureCapturesTheExpectedEnvironment(string provider, string fixture)
    {
        SessionEnvironment captured = Capture(provider, fixture);

        JsonNode expected = JsonNode.Parse(File.ReadAllText(
            Path.Combine(Folder(provider), FixtureFile(provider, fixture, "environment.json"))))!;
        JsonNode actual = JsonSerializer.SerializeToNode(captured, XpingSerializerOptions.FileOptions)!;
        Assert.True(JsonNode.DeepEquals(expected, actual), $"Expected {expected.ToJsonString()}, got {actual.ToJsonString()}.");
    }

    [Fact]
    public void EveryProviderHasEnvironmentFixtures() =>
        Assert.Equal(["azure-devops", "github", "gitlab"], FixtureFiles().Select(f => f.Provider).Distinct().Order(StringComparer.Ordinal));

    private static IEnumerable<(string Provider, string Fixture)> FixtureFiles() =>
        Directory.GetFiles(RepositoryPaths.Combine("samples", "providers"), "*environment.json", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(file => Path.GetRelativePath(RepositoryPaths.Combine("samples", "providers"), file).Replace('\\', '/').Split('/'))
            .Select(path => (path[0], path.Length == 3 ? path[1] : path[1][..^".environment.json".Length]));

    [Fact]
    public void HostedVmsOfOneImageShareAKey()
    {
        SessionEnvironment one = Capture("github", "pr-same-repo");
        SessionEnvironment other = Capture("github", "pr-fork");

        Assert.NotEqual(one.Runner!.Name, other.Runner!.Name);
        Assert.Equal(one.Key, other.Key);
    }

    [Fact]
    public void MatrixLegsOnOneImageGetDifferentKeys()
    {
        Func<string, string?> leg1 = Variables(
            ("CI_JOB_NAME", "rspec: [2.7, mysql]"), ("CI_RUNNER_DESCRIPTION", "runner-1"));
        Func<string, string?> leg2 = Variables(
            ("CI_JOB_NAME", "rspec: [3.0, postgres]"), ("CI_RUNNER_DESCRIPTION", "runner-1"));

        Assert.NotEqual(
            EnvironmentCapture.Capture(CiProvider.GitLab, leg1, Host).Key,
            EnvironmentCapture.Capture(CiProvider.GitLab, leg2, Host).Key);
    }

    [Fact]
    public void ARunnerNameNeverEntersTheKey()
    {
        SessionEnvironment environment = Capture("github", "pr-same-repo");

        Assert.DoesNotContain("GitHub Actions", environment.Key, StringComparison.Ordinal);
        Assert.Equal(
            environment.Key,
            EnvironmentCapture.Build(environment.Job, Runner("github", "pr-same-repo") with { Name = "other" }, Host).Key);
    }

    [Fact]
    public void CpuCountNeverEntersTheKey() =>
        Assert.Equal(
            EnvironmentCapture.Build(null, null, Host).Key,
            EnvironmentCapture.Build(null, null, Host with { CpuCount = 64 }).Key);

    [Fact]
    public void ImageVersionNeverEntersTheKey()
    {
        // Recorded on two versions of one image. Same workflow, job and image.
        Assert.NotEqual(Fixture("github", "pr-same-repo")("ImageVersion"), Fixture("github", "pr-copilot")("ImageVersion"));
        Assert.Equal(Capture("github", "pr-same-repo").Key, Capture("github", "pr-copilot").Key);
    }

    [Fact]
    public void TagsAreSortedAndDeduplicated()
    {
        Assert.Equal(["saas-linux-small-amd64"], Runner("gitlab", "mr").Tags);
        Assert.Equal(["a", "b"], EnvironmentCapture.ParseTags("[\"b\", \" a \", 1, \"b\", null]"));
        Assert.Null(EnvironmentCapture.ParseTags("[\"\", \" \"]"));
        Assert.Null(EnvironmentCapture.ParseTags("docker,linux"));
        Assert.Null(EnvironmentCapture.ParseTags("{\"tags\":[]}"));
    }

    [Fact]
    public void RunnerTagsStayOutOfTheKey()
    {
        SessionEnvironment environment = Capture("gitlab", "mr");

        Assert.Equal(["saas-linux-small-amd64"], environment.RunnerClass!.Tags);
        Assert.Equal("linux-x64/job:record", environment.Key);
    }

    [Theory]
    [InlineData(CiProvider.GitHub, "RUNNER_OS", "Windows", "RUNNER_ARCH", "ARM64")]
    [InlineData(CiProvider.AzureDevOps, "AGENT_OS", "Windows_NT", "AGENT_OSARCHITECTURE", "ARM64")]
    public void ProviderOsAndArchitectureWinOverTheProcess(CiProvider provider, string osVariable, string os, string archVariable, string arch)
    {
        // An x64 test host under emulation on an Arm64 runner: the provider names the machine.
        SessionEnvironment environment = EnvironmentCapture.Capture(provider, Variables((osVariable, os), (archVariable, arch)), Host);

        Assert.Equal((RunnerOs.Windows, RunnerArch.Arm64), (environment.RunnerClass!.Os, environment.RunnerClass.Arch));
        Assert.Equal("windows-arm64", environment.Key);
    }

    [Theory]
    [InlineData(CiProvider.GitHub)]
    [InlineData(CiProvider.GitLab)]
    [InlineData(CiProvider.AzureDevOps)]
    public void WithoutProviderVariablesTheProcessIsUsed(CiProvider provider)
    {
        // GitLab's CI_RUNNER_EXECUTABLE_ARCH is the runner manager's, never the job machine's.
        SessionEnvironment environment = EnvironmentCapture.Capture(
            provider, Variables(("CI_RUNNER_EXECUTABLE_ARCH", "linux/arm64"), ("RUNNER_OS", "BeOS")), Host);

        Assert.Equal((RunnerOs.Linux, RunnerArch.X64), (environment.RunnerClass!.Os, environment.RunnerClass.Arch));
        Assert.Equal(4, environment.Runner!.CpuCount);
    }

    [Fact]
    public void ALocalRunUsesOnlyHostFacts()
    {
        SessionEnvironment environment = EnvironmentCapture.Capture(
            null, Variables(("GITHUB_JOB", "test"), ("RUNNER_OS", "Windows")), new HostFacts(RunnerOs.MacOS, RunnerArch.Arm64, 8));

        Assert.Equal("macos-arm64", environment.Key);
        Assert.Null(environment.Job);
        Assert.Equal(new RunnerInfo { CpuCount = 8 }, environment.Runner);
    }

    [Theory]
    [InlineData(null, null, null, null)]
    [InlineData("true", null, null, CiProvider.GitHub)]
    [InlineData(null, " TRUE ", null, CiProvider.GitLab)]
    [InlineData(null, null, "True", CiProvider.AzureDevOps)]
    [InlineData("false", null, "True", CiProvider.AzureDevOps)]
    [InlineData("true", "true", null, null)]
    [InlineData("true", "true", "true", null)]
    [InlineData("1", null, null, null)]
    public void DetectProviderNeedsExactlyOneMarker(string? github, string? gitlab, string? azure, CiProvider? expected)
    {
        var values = new List<(string, string)>();
        if (github is not null)
            values.Add(("GITHUB_ACTIONS", github));
        if (gitlab is not null)
            values.Add(("GITLAB_CI", gitlab));
        if (azure is not null)
            values.Add(("TF_BUILD", azure));

        Assert.Equal(expected, EnvironmentCapture.DetectProvider(Variables([.. values])));
    }

    [Fact]
    public void GitHubJobsAreQualifiedByTheirWorkflowFile()
    {
        Assert.Equal("ci.yml:test", Capture("github", "push-hosted").Job!.Name);
        Assert.Equal("nightly.yml:test", Capture("github", "schedule-test").Job!.Name);
        Assert.NotEqual(Capture("github", "push-hosted").Key, Capture("github", "schedule-test").Key);
    }

    [Fact]
    public void APullRequestAndAPushShareTheJobName() =>
        Assert.Equal(Capture("github", "pr-same-repo").Key, Capture("github", "push-default").Key);

    [Theory]
    [InlineData("acme/widgets/.github/workflows/ci.yml@refs/heads/main", "ci.yml")]
    [InlineData("acme/widgets/.github/workflows/ci.yml@refs/heads/feat@x", "ci.yml")]
    [InlineData("acme/widgets/.github/workflows/sub/ci.yml@refs/heads/main", "sub/ci.yml")]
    [InlineData("acme/widgets/.github/workflows/ci.yml", "ci.yml")]
    [InlineData("acme", null)]
    [InlineData(null, null)]
    public void ABranchWithAnAtSignKeepsTheJobName(string? workflowRef, string? expected) =>
        Assert.Equal(expected, EnvironmentCapture.WorkflowFile(workflowRef));

    [Fact]
    public void WithoutAWorkflowRefTheWorkflowNameIsUsed() =>
        Assert.Equal("CI:test", Capture("github", "no-workflow-ref").Job!.Name);

    [Theory]
    [InlineData("test 2/3", "2", "3", "test", null)]
    [InlineData("rspec: [2.7, mysql] 1/2", "1", "2", "rspec", "2.7, mysql")]
    [InlineData("test 2/3", "1", "3", "test 2/3", null)]
    public void AGitLabShardSuffixIsDropped(string jobName, string? index, string? total, string name, string? leg) =>
        Assert.Equal(new JobIdentity { Name = name, MatrixLeg = leg }, EnvironmentCapture.GitLabJob(jobName, index, total));

    [Fact]
    public void ANameEndingLikeAShardWithoutParallelIsKept()
    {
        Assert.Equal(new JobIdentity { Name = "build 1/2" }, EnvironmentCapture.GitLabJob("build 1/2", null, null));
        Assert.Equal("linux-x64/job:build 1%2F2", Capture("gitlab", "build-half").Key);
    }

    [Theory]
    [InlineData("rspec: [2.7, mysql]", "rspec", "2.7, mysql")]
    [InlineData("deploy [prod]", "deploy", "prod")]
    [InlineData("test []", "test", null)]
    [InlineData("test", "test", null)]
    public void AGitLabMatrixSuffixIsTheLeg(string jobName, string name, string? leg) =>
        Assert.Equal(new JobIdentity { Name = name, MatrixLeg = leg }, EnvironmentCapture.GitLabJob(jobName, null, null));

    [Fact]
    public void ABlankJobIsNoJob()
    {
        Assert.Null(EnvironmentCapture.ReadJob(CiProvider.GitLab, Variables(("CI_JOB_NAME", "  "))));
        Assert.Null(EnvironmentCapture.ReadJob(CiProvider.GitHub, Variables(("GITHUB_JOB", "test"))));
    }

    [Fact]
    public void AnAzureMatrixJobNameIsTheLeg() =>
        Assert.Equal(new JobIdentity { Name = "record-jobs:Test:matrix", MatrixLeg = "leg1" }, Capture("azure-devops", "matrix-leg1").Job);

    [Fact]
    public void AnAzureParallelSliceIsNoLeg() =>
        Assert.Equal(new JobIdentity { Name = "record-jobs:Test:shards" }, Capture("azure-devops", "parallel-2").Job);

    [Fact]
    public void TheDefaultStageIsLeftOut() =>
        Assert.Equal(new JobIdentity { Name = "record-no-stages:unit" }, Capture("azure-devops", "no-stages").Job);

    [Fact]
    public void AMicrosoftHostedAgentHasAnImageAndASelfHostedOneNone()
    {
        Assert.Equal("ubuntu26", Capture("azure-devops", "pr").RunnerClass!.Image);
        Assert.Null(Capture("azure-devops", "self-hosted").RunnerClass!.Image);
    }

    [Fact]
    public void AnAzureAgentSaysWhetherItIsSelfHosted()
    {
        Assert.Equal(RunnerType.Hosted, Capture("azure-devops", "pr").Runner!.Type);
        Assert.Equal(RunnerType.SelfHosted, Capture("azure-devops", "self-hosted").Runner!.Type);
        Assert.Null(EnvironmentCapture.ReadRunner(CiProvider.AzureDevOps, Variables(("AGENT_ISSELFHOSTED", "maybe"))).Type);
    }

    [Theory]
    [InlineData("Linux", Architecture.X64, RunnerOs.Linux, RunnerArch.X64)]
    [InlineData("Windows", Architecture.X86, RunnerOs.Windows, RunnerArch.X86)]
    [InlineData("OSX", Architecture.Arm64, RunnerOs.MacOS, RunnerArch.Arm64)]
    [InlineData("Linux", Architecture.Arm, RunnerOs.Linux, RunnerArch.Arm)]
    [InlineData("FreeBSD", Architecture.Wasm, null, null)]
    public void HostFactsMapEveryKnownValue(string platform, Architecture architecture, RunnerOs? os, RunnerArch? arch)
    {
        HostFacts facts = HostFacts.From(p => p == OSPlatform.Create(platform), architecture, 8);

        Assert.Equal(new HostFacts(os, arch, 8), facts);
        Assert.Null(HostFacts.From(_ => false, Architecture.X64, 0).CpuCount);
    }

    [Fact]
    public void HostFactsDescribeThisProcess()
    {
        HostFacts current = HostFacts.Current;

        Assert.NotNull(current.Os);
        Assert.NotNull(current.Arch);
        Assert.Equal(Environment.ProcessorCount, current.CpuCount);
    }

    private static SessionEnvironment Capture(string provider, string fixture) =>
        EnvironmentCapture.Capture(ProviderOf(provider), Fixture(provider, fixture), Host);

    private static RunnerFacts Runner(string provider, string fixture) =>
        EnvironmentCapture.ReadRunner(ProviderOf(provider), Fixture(provider, fixture));

    private static CiProvider ProviderOf(string directory) => directory switch
    {
        "github" => CiProvider.GitHub,
        "gitlab" => CiProvider.GitLab,
        "azure-devops" => CiProvider.AzureDevOps,
        _ => throw new ArgumentOutOfRangeException(nameof(directory), directory, "No such provider fixture directory."),
    };

    private static string Folder(string provider) => RepositoryPaths.Combine("samples", "providers", provider);

    // A recorded fixture is a folder (Spec 047 §3.1), a hand-written one <case>.env and its neighbours.
    private static string FixtureFile(string provider, string fixture, string file) =>
        Directory.Exists(Path.Combine(Folder(provider), fixture)) ? Path.Combine(fixture, file) : fixture + "." + file;

    // KEY=value lines, blank lines and # comments skipped.
    private static Func<string, string?> Fixture(string provider, string fixture)
    {
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(Path.Combine(Folder(provider), FixtureFile(provider, fixture, "env"))))
        {
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            int equals = line.IndexOf('=', StringComparison.Ordinal);
            variables[line[..equals]] = line[(equals + 1)..];
        }

        return name => variables.TryGetValue(name, out string? value) ? value : null;
    }

    private static Func<string, string?> Variables(params (string Name, string Value)[] values) =>
        name => values.FirstOrDefault(v => v.Name == name).Value;
}
