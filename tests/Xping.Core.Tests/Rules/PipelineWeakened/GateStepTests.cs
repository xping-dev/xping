// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.PipelineWeakened;

namespace Xping.Core.Tests.Rules.PipelineWeakened;

/// <summary>Spec 086 §5.2: the gate steps of each provider.</summary>
public sealed class GateStepTests
{
    [Fact]
    public void GitHubJobAndStepKeysAreRead()
    {
        GateStep step = Assert.Single(Steps(Xp010.Workflow, """
            jobs:
              other:
                uses: ./.github/workflows/reusable.yml
              unit:
                continue-on-error: true
                if: false
                steps:
                  - uses: actions/checkout@v4
                  - name: Run tests
                    run: dotnet test
                    continue-on-error: ${{ matrix.experimental }}
            """));

        Assert.Equal(("unit", "Run tests", "dotnet", "dotnet test", 10), (step.Job, step.Label, step.Runner, step.Command.Text, step.Command.Line));
        Assert.Equal([("step", "${{ matrix.experimental }}", 11), ("job", "true", 5)], step.Allowed.Select(k => (k.Slot, k.Value, k.Line)));
        Assert.Equal(("if", "false", 6), (step.Disabled!.Key, step.Disabled.Value, step.Disabled.Line));
    }

    [Fact]
    public void CompositeActionStepsAreRead()
    {
        GateStep step = Assert.Single(Steps(".github/actions/test/action.yml", "runs:\n  steps:\n    - run: pytest\n      shell: bash\n      if: ${{ false }}\n"));

        Assert.Equal(("runs", "pytest", "if"), (step.Job, step.Label, step.Disabled!.Key));
    }

    [Fact]
    public void GitLabHiddenJobsAreNotJobs() =>
        Assert.Equal(["unit"], Steps(Xp010.GitLabCi, """
            default:
              before_script: [echo]
            variables:
              script: dotnet test
            .hidden:
              script: dotnet test
            unit:
              script: dotnet test
            """).Select(s => s.Job));

    [Fact]
    public void GitLabExtendsMergesDeeply()
    {
        GateStep step = Assert.Single(Steps(Xp010.GitLabCi, """
            .base:
              script: pytest
              when: manual
            .middle:
              extends: .base
              when: on_success
            .soft:
              allow_failure:
                exit_codes: 2
            .other:
              script: npm test
            unit:
              extends: [.other, .soft, .middle]
            """));

        Assert.Equal("pytest", step.Command.Text);
        Assert.Null(step.Disabled);
        Assert.Equal(("allow_failure", "{ exit_codes: 2 }"), (Assert.Single(step.Allowed).Key, step.Allowed[0].Value));
    }

    [Fact]
    public void GitLabExtendsStopsAtACycle()
    {
        IReadOnlyList<GateStep> steps = Steps(Xp010.GitLabCi, """
            a:
              extends: [b, missing]
              script: pytest
            b:
              extends: a
            """);

        Assert.Equal([("a", "pytest"), ("b", "pytest")], steps.Select(s => (s.Job, s.Command.Text)));
    }

    [Fact]
    public void GitLabExtendsStopsAfterElevenLevels()
    {
        string chain = string.Concat(Enumerable.Range(0, 12).Select(i => $"j{i}:\n  extends: j{i + 1}\n")) + "j12:\n  script: pytest\n";

        Assert.Equal([.. Enumerable.Range(1, 12).Select(i => $"j{i}")], Steps(Xp010.GitLabCi, chain).Select(s => s.Job));
    }

    [Fact]
    public void GitLabDefaultBeforeScriptApplies()
    {
        const string Text = "default:\n  before_script: [dotnet test]\na:\n  script: echo\nb:\n  before_script: []\n  script: echo\n";

        Assert.Equal(["a"], Steps(Xp010.GitLabCi, Text).Select(s => s.Job));
    }

    [Fact]
    public void AReferenceItemIsSkipped()
    {
        GateStep step = Assert.Single(Steps(Xp010.GitLabCi, """
            a:
              script:
                - !reference [dotnet test, script]
                - [echo, [pytest]]
            b:
              script: !reference [dotnet test]
            """));

        Assert.Equal(("a", "pytest"), (step.Job, Assert.Single(step.Commands).Command.Text));
    }

    [Fact]
    public void AzureStagesJobsAndRootStepsAreRead()
    {
        IReadOnlyList<GateStep> steps = Steps(Xp010.AzurePipelines, """
            steps:
              - script: dotnet test
            jobs:
              - job: Lint
                steps:
                  - pwsh: npm test
                    displayName: Web
              - template: more.yml
            stages:
              - stage: Verify
                condition: false
                jobs:
                  - job: Unit
                    continueOnError: true
                    steps:
                      - bash: pytest
                  - deployment: Prod
                    strategy:
                      runOnce: {}
            """);

        Assert.Equal([("", "dotnet test"), ("Lint", "Web"), ("Verify/Unit", "pytest")], steps.Select(s => (s.Job, s.Label)));
        Assert.Equal(("stage", "condition"), (steps[2].Disabled!.Slot, steps[2].Disabled!.Key));
        Assert.Equal("job", Assert.Single(steps[2].Allowed).Slot);
    }

    [Fact]
    public void DotNetCoreCliTestIsADotnetCommand()
    {
        GateStep step = Assert.Single(Steps(Xp010.AzurePipelines, """
            steps:
              - task: DotNetCoreCLI@2
                inputs:
                  command: build
              - task: DotNetCoreCLI@2
                inputs:
                  command: test
                  arguments: --filter "A B"
            """));

        Assert.Equal(("dotnet", "dotnet test --filter \"A B\""), (step.Runner, step.Command.Text));
        Assert.Equal(["--filter", "A B"], step.Command.Arguments);
    }

    [Fact]
    public void VsTestTaskFilterIsAFilter()
    {
        static string Task(string inputs) => $"steps:\n  - task: VSTest@3\n    inputs:\n      platform: x64\n{inputs}";

        Finding finding = Assert.Single(Xp010.Azure(Task(string.Empty), Task("      testFiltercriteria: Category=Fast\n")));
        Assert.Equal("Test filter added to `VSTest`: `testFiltercriteria=Category=Fast`.", finding.Message);
        Assert.Equal(5, finding.PrimaryLocation!.Span!.Line);
    }

    [Fact]
    public void AKindChangeIsADeleteAndAnAdd()
    {
        // The same text is a step to Azure and a job list to GitLab.
        Finding finding = Assert.Single(Xp010.Run(Xp010.Renamed("azure-pipelines.yml", ".gitlab-ci.yml", "steps:\n  - script: dotnet test\n", "unit:\n  script: pytest\n")));

        Assert.Equal("testStepRemoved", finding.Evidence[0].Kind);
        Assert.Equal(new FileSubject(".gitlab-ci.yml"), finding.Subject);
        Assert.Equal(("azure-pipelines.yml", LocationSide.Base, ".gitlab-ci.yml"), (finding.PrimaryLocation!.Path, finding.PrimaryLocation.Side, finding.PrimaryLocation.HeadPath));
    }

    [Fact]
    public void AKindChangeThatKeepsTheCommandIsSilent() =>
        Assert.Empty(Xp010.Run(Xp010.Renamed("azure-pipelines.yml", ".gitlab-ci.yml", "steps:\n  - script: pytest\n", "unit:\n  script: pytest\n")));

    private static IReadOnlyList<GateStep> Steps(string path, string text) =>
        PipelineSide.Of(path, LocationSide.Head, PipelineSide.KindOf(path)!.Value, text).Steps;
}
