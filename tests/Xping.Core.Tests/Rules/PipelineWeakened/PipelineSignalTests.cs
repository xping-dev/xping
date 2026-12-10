// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Rules.PipelineWeakened;

namespace Xping.Core.Tests.Rules.PipelineWeakened;

/// <summary>Spec 086 §4.3, §5.5, §5.6: what fires on a pair of steps.</summary>
public sealed class PipelineSignalTests
{
    private const string Run = "dotnet test";

    private static readonly string Plain = Xp010.Job(Run);

    // failureAllowed

    [Fact]
    public void ContinueOnErrorOnAStepFires()
    {
        Finding finding = Assert.Single(Xp010.GitHub(Plain, Xp010.Job(Run, step: "continue-on-error: true")));

        Assert.Equal("Test step `dotnet test` may now fail without failing the build: `continue-on-error: true`.", finding.Message);
        Assert.Equal(("head", "test", "continue-on-error", "true"), (Data(finding, "side"), Data(finding, "job"), Data(finding, "key"), Data(finding, "value")));
    }

    [Fact]
    public void ContinueOnErrorOnTheJobFires() =>
        Assert.Equal(["failureAllowed"], Xp010.Kinds(Xp010.GitHub(Plain, Xp010.Job(Run, job: "continue-on-error: true"))));

    [Fact]
    public void AJobTrueIsNotHiddenByAStepFalse() =>
        Assert.Equal(["failureAllowed"], Xp010.Kinds(Xp010.GitHub(Plain, Xp010.Job(Run, step: "continue-on-error: false", job: "continue-on-error: true"))));

    [Fact]
    public void EachKeyIsComparedWithItself() =>
        Assert.Equal(["failureAllowed"], Xp010.Kinds(Xp010.GitHub(
            Xp010.Job(Run, job: "continue-on-error: true"),
            Xp010.Job(Run, step: "continue-on-error: true", job: "continue-on-error: true"))));

    [Fact]
    public void AnExpressionCountsAsAllowed() =>
        Assert.Equal(["failureAllowed"], Xp010.Kinds(Xp010.GitHub(Plain, Xp010.Job(Run, step: "continue-on-error: ${{ matrix.experimental }}"))));

    [Theory]
    [InlineData("false")]
    [InlineData("\"False\"")]
    [InlineData("no")]
    [InlineData("OFF")]
    public void LiteralFalseDoesNotFire(string value) =>
        Assert.Empty(Xp010.GitHub(Plain, Xp010.Job(Run, step: "continue-on-error: " + value)));

    [Theory]
    [InlineData("  allow_failure: true\n")]
    [InlineData("  allow_failure:\n    exit_codes: 137\n")]
    [InlineData("  rules:\n    - if: $X\n      allow_failure: true\n    - when: always\n")]
    public void AllowFailureFires(string keys) =>
        Assert.Equal(["failureAllowed"], Xp010.Kinds(Xp010.GitLab(GitLabJob(string.Empty), GitLabJob(keys))));

    [Fact]
    public void AllowFailureExitCodesFires() =>
        Assert.Equal(
            "Test step `pytest` may now fail without failing the build: `allow_failure: { exit_codes: 137 }`.",
            Assert.Single(Xp010.GitLab(GitLabJob(string.Empty), GitLabJob("  allow_failure:\n    exit_codes: 137\n"))).Message);

    [Fact]
    public void AllowFailureInARulesEntryFires()
    {
        Finding finding = Assert.Single(Xp010.GitLab(GitLabJob(string.Empty), GitLabJob("  rules:\n    - if: $X\n      allow_failure: true\n")));

        Assert.Equal(5, finding.PrimaryLocation!.Span!.Line);
    }

    [Theory]
    [InlineData("steps:\n  - script: pytest\n    continueOnError: true\n", "steps:\n  - script: pytest\n")]
    [InlineData("jobs:\n  - job: A\n    continueOnError: true\n    steps:\n      - script: pytest\n", "jobs:\n  - job: A\n    steps:\n      - script: pytest\n")]
    public void AzureContinueOnErrorFires(string head, string @base) =>
        Assert.Equal(["failureAllowed"], Xp010.Kinds(Xp010.Azure(@base, head)));

    // testStepDisabled

    [Theory]
    [InlineData("false")]
    [InlineData("${{ false }}")]
    public void IfFalseFires(string value)
    {
        Assert.Equal(["testStepDisabled"], Xp010.Kinds(Xp010.GitHub(Plain, Xp010.Job(Run, step: "if: " + value))));
        Assert.Equal(["testStepDisabled"], Xp010.Kinds(Xp010.GitHub(Plain, Xp010.Job(Run, job: "if: " + value))));
    }

    [Fact]
    public void OtherConditionsAreSilent() =>
        Assert.Empty(Xp010.GitHub(Plain, Xp010.Job(Run, step: "if: github.event_name == 'push'")));

    [Theory]
    [InlineData("manual")]
    [InlineData("never")]
    public void WhenManualFires(string when) =>
        Assert.Equal(["testStepDisabled"], Xp010.Kinds(Xp010.GitLab(GitLabJob(string.Empty), GitLabJob($"  when: {when}\n"))));

    [Theory]
    [InlineData("  rules:\n    - when: never\n", true)]
    [InlineData("  rules:\n    - if: $X\n      when: manual\n    - when: never\n", true)]
    [InlineData("  rules:\n    - when: never\n    - if: $X\n", false)]
    [InlineData("  rules: []\n", false)]
    public void EveryRuleNeverFires(string rules, bool fires) =>
        Assert.Equal(fires ? ["testStepDisabled"] : [], Xp010.Kinds(Xp010.GitLab(GitLabJob(string.Empty), GitLabJob(rules))));

    [Theory]
    [InlineData("    enabled: false\n")]
    [InlineData("    condition: false\n")]
    [InlineData("    condition: ${{ false }}\n")]
    public void EnabledFalseFires(string key) =>
        Assert.Equal(["testStepDisabled"], Xp010.Kinds(Xp010.Azure("steps:\n  - script: pytest\n", "steps:\n  - script: pytest\n" + key)));

    [Theory]
    [InlineData("        condition: false\n", "")]
    [InlineData("", "    condition: false\n")]
    public void AnAzureJobOrStageConditionFires(string job, string stage)
    {
        static string Text(string job, string stage) =>
            $"stages:\n  - stage: S\n{stage}    jobs:\n      - job: J\n{job}        steps:\n          - script: pytest\n";

        Assert.Equal(["testStepDisabled"], Xp010.Kinds(Xp010.Azure(Text(string.Empty, string.Empty), Text(job, stage))));
    }

    // exitCodeMasked

    [Theory]
    [InlineData("dotnet test || true")]
    [InlineData("dotnet test || :")]
    [InlineData("dotnet test || exit 0")]
    [InlineData("dotnet test || return 0")]
    [InlineData("dotnet test || echo failed")]
    public void OrTrueFires(string script)
    {
        Finding finding = Assert.Single(Xp010.GitHub(Plain, Xp010.Job(script)));

        Assert.Equal(("exitCodeMasked", "orTrue"), (finding.Evidence[0].Kind, Data(finding, "construct")));
        Assert.Equal($"Exit code of `dotnet test` masked: `{script}`.", finding.Message);
    }

    [Theory]
    [InlineData("dotnet test && echo ok || true")]
    [InlineData("dotnet test | tee log || true", "shell: bash")]
    public void OrTrueLaterInTheListFires(string script, string step = "") =>
        Assert.Equal("orTrue", Xp010.Construct(Xp010.GitHub(Xp010.Job(Run, step), Xp010.Job(script, step))));

    [Theory]
    [InlineData("dotnet test || exit 1")]
    [InlineData("dotnet test; lint || true")]
    [InlineData("lint || true; dotnet test")]
    public void AnotherListIsSilent(string script) => Assert.Empty(Xp010.GitHubScript(Run, script));

    [Theory]
    [InlineData("bash", "dotnet test; true")]
    [InlineData("script", "dotnet test; exit 0")]
    [InlineData("pwsh", "dotnet test; exit 0")]
    public void ThenSucceedFiresWithoutErrexit(string key, string script) =>
        Assert.Equal("thenSucceed", Xp010.Construct(Xp010.Azure($"steps:\n  - {key}: dotnet test\n", $"steps:\n  - {key}: {script}\n")));

    [Theory]
    [InlineData("")]
    [InlineData("shell: bash")]
    [InlineData("shell: sh")]
    public void ThenSucceedUnderErrexitIsSilent(string step) => Assert.Empty(Xp010.GitHubScript(Run, "dotnet test; true", step));

    [Theory]
    [InlineData("set +e")]
    [InlineData("set +o errexit")]
    [InlineData("set -x +e")]
    public void SetPlusEFires(string set)
    {
        Finding finding = Assert.Single(Xp010.GitHub(Plain, Xp010.Job(set + "\ndotnet test")));

        Assert.Equal("errexitOff", Data(finding, "construct"));
        Assert.Equal(7, finding.PrimaryLocation!.Span!.Line);
        Assert.Equal($"Exit code of `dotnet test` masked: `{set}`.", finding.Message);
    }

    [Theory]
    [InlineData("set +e\ndotnet test\nrc=$?\nexit $rc")]
    [InlineData("set +e\ndotnet test\nrc=$?\nset -e\nexit \"$rc\"")]
    [InlineData("set +e\ndotnet test\nexit $?")]
    public void ARestoredExitCodeIsSilent(string script) => Assert.Empty(Xp010.GitHubScript(Run, script));

    [Fact]
    public void SetMinusEBeforeTheTestIsSilent() => Assert.Empty(Xp010.GitHubScript(Run, "set +e\nlint\nset -e\ndotnet test"));

    [Fact]
    public void SetPlusEAfterTheTestIsSilent() => Assert.Empty(Xp010.GitHubScript(Run, "dotnet test\nset +e"));

    [Theory]
    [InlineData("bash", "dotnet test\nexit 0")]
    [InlineData("pwsh", "dotnet test\n$LASTEXITCODE = 0")]
    [InlineData("powershell", "dotnet test\n$global:LASTEXITCODE=0")]
    public void ExitZeroAfterTheTestFires(string key, string script)
    {
        Assert.Equal(["exitCodeMasked"], Xp010.AzureScript(key, Run, script));
    }

    [Fact]
    public void ExitZeroUnderErrexitIsSilent()
    {
        Assert.Empty(Xp010.GitHubScript(Run, "dotnet test\nexit 0"));
        Assert.Empty(Xp010.GitLabScript(Run, "dotnet test\nexit 0"));
    }

    [Fact]
    public void ExitZeroAfterSetPlusEFiresToo() =>
        Assert.Equal(
            ["errexitOff", "exitZero"],
            Xp010.GitHub(Plain, Xp010.Job("set +e\ndotnet test\nexit 0")).Select(f => Data(f, "construct")).Order(StringComparer.Ordinal));

    [Theory]
    [InlineData("windows-latest", "exitCodeMasked")]
    [InlineData("[self-hosted, Windows]", "exitCodeMasked")]
    [InlineData("ubuntu-latest", null)]
    [InlineData("\"${{ matrix.os }}\"", null)]
    public void TheShellComesFromTheRunner(string runsOn, string? kind) =>
        Assert.Equal(kind is null ? [] : [kind], Xp010.GitHubScript(Run, "dotnet test\nexit 0", runsOn: runsOn));

    [Fact]
    public void TheShellComesFromDefaults()
    {
        const string Pwsh = "defaults: { run: { shell: pwsh } }";
        const string Script = "dotnet test\nexit 0";

        Assert.Equal("exitZero", Xp010.Construct(Xp010.GitHub(Xp010.Job(Run, job: Pwsh), Xp010.Job(Script, job: Pwsh))));
        Assert.Equal("exitZero", Xp010.Construct(Xp010.GitHub(Plain + Pwsh + "\n", Xp010.Job(Script) + Pwsh + "\n")));
        Assert.Empty(Xp010.GitHub(Xp010.Job(Run, "shell: bash", Pwsh), Xp010.Job(Script, "shell: bash", Pwsh)));
    }

    [Fact]
    public void AnUnknownShellStillHasOrTrue()
    {
        string[] scripts = ["dotnet test; true", "dotnet test | tee log", "dotnet test\nexit 0"];

        Assert.All(scripts, s => Assert.Empty(Xp010.GitHubScript(Run, s, runsOn: "\"${{ matrix.os }}\"")));
        Assert.Equal(["exitCodeMasked"], Xp010.GitHubScript(Run, "dotnet test || true", runsOn: "\"${{ matrix.os }}\""));
    }

    [Fact]
    public void APipeWithoutPipefailFires()
    {
        Assert.Equal("piped", Xp010.Construct(Xp010.GitHub(Plain, Xp010.Job("dotnet test | tee log"))));
        Assert.Equal(["exitCodeMasked"], Xp010.AzureScript("bash", Run, "dotnet test | tee log"));
        Assert.Equal(["exitCodeMasked"], Xp010.GitHubScript(Run, "dotnet test | tee log", "shell: bash -e {0}"));
    }

    [Theory]
    [InlineData("set -o pipefail\ndotnet test | tee log")]
    [InlineData("set -eo pipefail\ndotnet test | tee log")]
    [InlineData("set -euo pipefail; dotnet test | tee log")]
    public void APipeAfterSetPipefailIsSilent(string script) => Assert.Empty(Xp010.GitHubScript(Run, script));

    [Theory]
    [InlineData("shell: bash")]
    [InlineData("shell: bash -eo pipefail {0}")]
    [InlineData("shell: pwsh")]
    public void AShellThatKeepsThePipesExitCodeIsSilent(string step) => Assert.Empty(Xp010.GitHubScript(Run, "dotnet test | tee log", step));

    [Fact]
    public void AGitLabPipeIsSilent() => Assert.Empty(Xp010.GitLabScript(Run, "dotnet test | tee log"));

    // Flags

    [Theory]
    [InlineData("dotnet test", "--filter A")]
    [InlineData("dotnet test", "--filter-class A")]
    [InlineData("dotnet test", "--treenode-filter /A")]
    [InlineData("dotnet test", "-p:VSTestTestCaseFilter=A")]
    [InlineData("vstest.console a.dll", "/TestCaseFilter:A")]
    [InlineData("vstest.console a.dll", "--testcasefilter:A")]
    [InlineData("vstest.console a.dll", "/Tests:A")]
    [InlineData("vstest.console a.dll", "--Tests:A")]
    [InlineData("pytest", "-k A")]
    [InlineData("python -m pytest", "-m A")]
    [InlineData("pytest", "--deselect A")]
    [InlineData("pytest", "--ignore=A")]
    [InlineData("pytest", "--ignore-glob=A")]
    [InlineData("npm test", "-- -t A")]
    [InlineData("jest", "--testNamePattern A")]
    [InlineData("jest", "--testPathPattern A")]
    [InlineData("jest", "--testPathPatterns A")]
    [InlineData("jest", "--testPathIgnorePatterns A")]
    [InlineData("vitest", "--exclude A")]
    [InlineData("mvn test", "-Dtest=A")]
    [InlineData("mvn test", "-Dit.test=A")]
    [InlineData("mvn test", "-Dgroups=A")]
    [InlineData("mvn test", "-DexcludedGroups=A")]
    [InlineData("gradle test", "--tests A")]
    [InlineData("go test", "-run A")]
    [InlineData("go test", "-skip=A")]
    public void AnAddedFilterFires(string command, string flag) =>
        Assert.Equal(["testFilterAdded"], Xp010.GitHubScript(command, $"{command} {flag}"));

    [Fact]
    public void TheModuleSwitchOfPytestIsNotAFilter() => Assert.Empty(Xp010.GitHubScript("pytest", "pytest -x"));

    [Fact]
    public void AChangedFilterIsMediumWithCeilingInfo()
    {
        Finding finding = Assert.Single(Xp010.GitHub(Xp010.Job("dotnet test --filter A"), Xp010.Job("dotnet test --filter B")));

        Assert.Equal((DetectionConfidence.Medium, PolicyLevel.Info), (finding.Confidence, finding.Ceiling));
        Assert.Equal("Test filter on `dotnet test --filter A` changed from `A` to `B`.", finding.Message);
        Assert.Equal(("--filter", "A", "B"), (Data(finding, "flag"), Data(finding, "oldValue"), Data(finding, "newValue")));
    }

    [Theory]
    [InlineData("dotnet test --filter A", "dotnet test")]
    [InlineData("dotnet test --filter A", "dotnet test --filter 'A'")]
    [InlineData("dotnet test --filter A", "dotnet test --filter=A")]
    [InlineData("vstest.console /TestCaseFilter:A", "vstest.console --TestCaseFilter:A")]
    public void ARemovedFilterIsSilent(string old, string @new) => Assert.Empty(Xp010.GitHubScript(old, @new));

    [Fact]
    public void EveryOccurrenceOfAFilterCounts()
    {
        Finding finding = Assert.Single(Xp010.GitHub(Xp010.Job("pytest --ignore a"), Xp010.Job("pytest --ignore a --ignore b")));

        Assert.Equal(("testFilterChanged", "a b"), (finding.Evidence[0].Kind, Data(finding, "newValue")));
    }

    [Theory]
    [InlineData("dotnet test", "-t")]
    [InlineData("dotnet test", "--list-tests")]
    [InlineData("vstest.console a.dll", "/ListTests")]
    [InlineData("vstest.console a.dll", "--ListTests")]
    [InlineData("pytest", "--collect-only")]
    [InlineData("pytest", "--co")]
    [InlineData("jest", "--listTests")]
    [InlineData("mvn verify", "-DskipTests")]
    [InlineData("mvn verify", "-DskipITs")]
    [InlineData("mvn verify", "-Dmaven.test.skip=true")]
    [InlineData("gradle build", "-x test")]
    [InlineData("gradle build", "--exclude-task test")]
    [InlineData("go test", "-list")]
    public void ASkipFlagFires(string command, string flag)
    {
        Finding finding = Assert.Single(Xp010.GitHub(Xp010.Job(command), Xp010.Job($"{command} {flag}")));

        Assert.Equal($"Tests skipped on `{command}`: `{flag}`.", finding.Message);
        Assert.Equal("testsSkipped", finding.Evidence[0].Kind);
    }

    [Theory]
    [InlineData("dotnet test", "--ignore-exit-code 8", "--ignore-exit-code")]
    [InlineData("jest", "--passWithNoTests", "--passWithNoTests")]
    [InlineData("mvn test", "-Dmaven.test.failure.ignore=true", "-Dmaven.test.failure.ignore=true")]
    [InlineData("mvn test", "-DtestFailureIgnore=true", "-DtestFailureIgnore=true")]
    public void AnIgnoreFlagFires(string command, string flag, string shown) =>
        Assert.Equal(
            $"Test failures ignored on `{command}`: `{shown}`.",
            Assert.Single(Xp010.GitHub(Xp010.Job(command), Xp010.Job($"{command} {flag}"))).Message);

    [Theory]
    [InlineData("mvn verify", "-DskipTests=false")]
    [InlineData("mvn verify", "-Dmaven.test.failure.ignore=false")]
    [InlineData("jest", "--passWithNoTests=false")]
    public void ASkipFlagSetToFalseIsSilent(string command, string flag) => Assert.Empty(Xp010.GitHubScript(command, $"{command} {flag}"));

    [Theory]
    [InlineData("-p:Threshold=80", "-p:Threshold=60", "Coverage threshold lowered from `80` to `60`.")]
    [InlineData("-p:Threshold=80", "", "Coverage threshold `80` removed.")]
    [InlineData("/p:Threshold=80%2c90", "/p:Threshold=80%2c85", "Coverage threshold lowered from `80%2c90` to `80%2c85`.")]
    [InlineData("/p:Threshold=\\\"80,70\\\"", "/p:Threshold=\\\"10,70\\\"", "Coverage threshold lowered from `80,70` to `10,70`.")]
    [InlineData("--property:Threshold=80 -p:Threshold=90", "--property:Threshold=80 -p:Threshold=70", "Coverage threshold lowered from `90` to `70`.")]
    [InlineData("-p:Threshold=80", "-p:Threshold=80 -p:A=1", null)]
    [InlineData("-p:Threshold=80", "-p:Threshold=90", null)]
    [InlineData("-p:Threshold=80", "-p:Threshold=$X", null)]
    [InlineData("", "-p:Threshold=10", null)]
    public void ALoweredThresholdFires(string old, string @new, string? message) =>
        Assert.Equal(
            message is null ? [] : [message],
            Xp010.GitHub(Xp010.Job($"dotnet test {old}"), Xp010.Job($"dotnet test {@new}")).Select(f => f.Message));

    [Fact]
    public void AnEscapedQuoteHidesNothingAfterIt() =>
        Assert.Equal(
            ["coverageThresholdLowered", "exitCodeMasked", "testsSkipped"],
            Xp010.GitHubScript(
                "dotnet test /p:Threshold=\\\"80,70\\\"",
                "dotnet test /p:Threshold=\\\"10,70\\\" --list-tests || true").Order(StringComparer.Ordinal));

    [Fact]
    public void MsBuildPropertiesIgnoreCase() =>
        Assert.Equal(["coverageThresholdLowered"], Xp010.GitHubScript("dotnet test -p:Threshold=80", "dotnet test -P:THRESHOLD=60"));

    // Gates

    [Fact]
    public void ANonTestStepNeverFires() => Assert.Empty(Xp010.GitHub(Xp010.Job("dotnet build"), Xp010.Job("dotnet build || true", "if: false")));

    [Fact]
    public void XpingCheckIsAGate()
    {
        Assert.Equal(["failureAllowed"], Xp010.Kinds(Xp010.GitHub(Xp010.Job("xping check"), Xp010.Job("xping check", "continue-on-error: true"))));
        Assert.Equal(["exitCodeMasked"], Xp010.GitHubScript("xping check", "xping check || true"));
        Assert.Equal(["testStepRemoved"], Xp010.GitHubScript("xping check", "echo done"));
    }

    [Theory]
    [InlineData("set +e\ndotnet test --list-tests --ignore-exit-code 8 | tee log || true", "continue-on-error: true\nif: false")]
    public void AWeakeningAlreadyOnBaseIsSilent(string script, string step) =>
        Assert.Empty(Xp010.GitHub(Xp010.Job(script, step), Xp010.Job("echo\n" + script, step)));

    // Triggers

    [Theory]
    [InlineData("[push, pull_request]", "push", "pull_request")]
    [InlineData("{ pull_request_target: }", "[push]", "pull_request_target")]
    [InlineData("{ push: , merge_group: }", "{ push: }", "merge_group")]
    public void PrTriggerRemovedFires(string old, string @new, string name)
    {
        Finding finding = Assert.Single(Xp010.GitHub(Xp010.Job(Run, on: old), Xp010.Job(Run, on: @new)));

        Assert.Equal($"Workflow with test steps no longer runs on `{name}`.", finding.Message);
        Assert.Equal((name, "head"), (Data(finding, "event"), Data(finding, "side")));
    }

    [Fact]
    public void ARemovedOnKeyAnchorsOnBase()
    {
        Finding finding = Assert.Single(Xp010.GitHub(Plain, Plain.Replace("on: pull_request\n", string.Empty, StringComparison.Ordinal)));

        Assert.Equal((LocationSide.Base, 1), (finding.PrimaryLocation!.Side, finding.PrimaryLocation.Span!.Line));
    }

    [Fact]
    public void TwoEventsRemovedAreOneFinding()
    {
        Finding finding = Assert.Single(Xp010.GitHub(Xp010.Job(Run, on: "[pull_request, merge_group]"), Xp010.Job(Run, on: "push")));

        Assert.Equal("Workflow with test steps no longer runs on `pull_request` (and 1 more).", finding.Message);
    }

    [Fact]
    public void AWorkflowWithoutGateStepsHasNoTriggerToRemove() =>
        Assert.Empty(Xp010.GitHub(Xp010.Job("echo"), Xp010.Job("echo", on: "push")));

    [Fact]
    public void ADeletedWorkflowIsNotATriggerRemoval() =>
        Assert.Equal(["testStepRemoved"], Xp010.Kinds(Xp010.Run(Xp010.Deleted(Xp010.Workflow, Plain))));

    [Theory]
    [InlineData("none")]
    [InlineData("false")]
    public void APrNoneFires(string pr)
    {
        const string Steps = "steps:\n  - script: pytest\n";

        Assert.Equal(["prTriggerRemoved"], Xp010.Kinds(Xp010.Azure("pr: [main]\n" + Steps, $"pr: {pr}\n" + Steps)));
        Assert.Empty(Xp010.Azure("pr: none\n" + Steps, $"pr: {pr}\n" + Steps));
    }

    // Sides

    [Fact]
    public void AHeadThatNoLongerParsesWithGatesOnBaseIsUnreadable()
    {
        Finding finding = Assert.Single(Xp010.GitHub(Plain, "on: pull_request\njobs: *missing\n"));

        Assert.Equal("Pipeline file no longer reads as YAML, so its test steps can't be checked.", finding.Message);
        Assert.Equal((2, "parseError"), (finding.PrimaryLocation!.Span!.Line, Data(finding, "reason")));
    }

    [Fact]
    public void AHeadThatNoLongerParsesWithoutGatesIsSilent() => Assert.Empty(Xp010.GitHub(Xp010.Job("echo"), "a: ["));

    // The file is still there, so its trigger is compared too (§5.6).
    [Fact]
    public void AnEmptyHeadRemovesTheStepsAndTheTrigger() =>
        Assert.Equal(["prTriggerRemoved", "testStepRemoved"], Xp010.Kinds(Xp010.GitHub(Plain, string.Empty)));

    [Fact]
    public void AnUnreadableBaseIsSilent() => Assert.Empty(Xp010.GitHub("a: [", Xp010.Job("dotnet test || true")));

    [Theory]
    [InlineData(ContentOmitted.Binary, "Pipeline file is now binary, so its test steps can't be checked.")]
    [InlineData(ContentOmitted.TooLarge, "Pipeline file is now over 1 MiB, so its test steps can't be checked.")]
    public void AnOmittedHeadIsUnreadable(ContentOmitted omitted, string message)
    {
        ChangedFile file = new(
            new SourceFilePair(Xp010.Workflow, null, FileChangeStatus.Modified, "other", Plain, null, omitted, OmittedSides.New),
            FileRole.Pipeline);

        Finding finding = Assert.Single(Xp010.Run(file));
        Assert.Equal(message, finding.Message);
        Assert.Null(finding.PrimaryLocation!.Span);
        Assert.False(finding.Evidence[0].Data.ContainsKey("line"));
    }

    [Fact]
    public void OtherRolesAreIgnored()
    {
        SourceFilePair pair = new(Xp010.Workflow, null, FileChangeStatus.Modified, "other", Plain, Xp010.Job("dotnet test || true"));

        Assert.Empty(Xp010.Run(new ChangedFile(pair, FileRole.Other)));
    }

    // The guide (Spec 086 §12)

    [Fact]
    public void EveryPatternIsInTheGuide()
    {
        string guide = RuleGuides.Section(RuleIds.PipelineWeakened, RuleGuideSection.WhatItFinds);
        string[] names =
        [
            "failureAllowed", "exitCodeMasked", "testStepDisabled", "testStepRemoved", "testFilterAdded", "testFilterChanged", "testsSkipped",
            "failuresIgnored", "coverageThresholdLowered", "prTriggerRemoved", "pipelineUnreadable",
            "testTimeoutLoosened", "testProjectDisabled", "testProjectRemoved", "policyLowered", "suppressionAdded", "analysisNarrowed",
            "orTrue", "thenSucceed", "errexitOff", "exitZero", "piped",
            .. TestConfigPatterns.Filters.Concat(TestConfigPatterns.Timeouts).Select(s => s.Name),
            .. TestConfigPatterns.FailureSwitches.Select(s => s.Name),
            TestConfigPatterns.FailSkips, BuildPatterns.IsTestProject, BuildPatterns.VsTestFilter, BuildPatterns.PlatformArguments, PipelinePatterns.Threshold,
            .. PipelinePatterns.Flags.SelectMany(f => f.Names.Select(n => f.Form switch
            {
                FlagForm.Prefix => n + "*",
                FlagForm.ExcludedTask => n + " test",
                _ => n,
            })),
        ];

        Assert.All(names, name => Assert.Contains($"`{name}`", guide, StringComparison.Ordinal));
    }

    private static string Data(Finding finding, string key) => Xp010.Text(finding.Evidence[0], key);

    private static string GitLabJob(string keys) => "test:\n  script: pytest\n" + keys;
}
