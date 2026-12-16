// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rerun;
using static Xping.Core.Tests.Rerun.Reruns;

namespace Xping.Core.Tests.Rerun;

public sealed class RunnerDetectionTests
{
    private static RerunPlan PlanOf(string command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return Plan(command.Split(' ', StringSplitOptions.RemoveEmptyEntries), [Test()]);
    }

    private static void AssertUnavailable(RerunPlan plan, RerunRunner runner, RerunUnavailableReason reason, string? program)
    {
        Assert.Equal(runner, plan.Runner);
        Assert.Empty(plan.Invocations);
        Assert.Empty(plan.Skipped);
        Assert.Equal((reason, program), (plan.Unavailable!.Reason, plan.Unavailable.Program));
        Assert.Empty(plan.Unavailable.TemplateErrors);
    }

    [Theory]
    [InlineData("npm test", "npm")]
    [InlineData("make test", "make")]
    [InlineData("./scripts/test.sh", "test.sh")]
    [InlineData("dotnet --diagnostics test", "dotnet")]
    [InlineData("dotnet run", "dotnet")]
    [InlineData("python -m unittest", "python")]
    [InlineData("python2 -m pytest", "python2")]
    [InlineData("npx mocha", "npx mocha")]
    [InlineData("yarn test", "yarn test")]
    [InlineData("pnpm test", "pnpm")]
    public void UnknownProgramsCantReRun(string command, string program) =>
        AssertUnavailable(PlanOf(command), RerunRunner.Unknown, RerunUnavailableReason.UnknownRunner, program);

    [Theory]
    [InlineData("pytest -q", RerunRunner.Pytest, "pytest")]
    [InlineData("py.test", RerunRunner.Pytest, "py.test")]
    [InlineData("/usr/bin/python3.12 -m pytest", RerunRunner.Pytest, "python3.12")]
    [InlineData("mvn test", RerunRunner.Maven, "mvn")]
    [InlineData(@".\mvnw.CMD test", RerunRunner.Maven, "mvnw.CMD")]
    [InlineData("./gradlew test", RerunRunner.Gradle, "gradlew")]
    [InlineData("gradlew.bat test", RerunRunner.Gradle, "gradlew.bat")]
    [InlineData("jest", RerunRunner.Jest, "jest")]
    [InlineData("vitest run", RerunRunner.Vitest, "vitest")]
    public void KnownRunnersWithoutABuilderSayNotBuilt(string command, RerunRunner runner, string program) =>
        AssertUnavailable(PlanOf(command), runner, RerunUnavailableReason.NotBuilt, program);

    [Theory]
    [InlineData("npx jest", RerunRunner.Jest)]
    [InlineData("npx.cmd jest", RerunRunner.Jest)]
    [InlineData("pnpm exec vitest", RerunRunner.Vitest)]
    [InlineData("yarn jest", RerunRunner.Jest)]
    [InlineData("bunx vitest", RerunRunner.Vitest)]
    [InlineData("uv run pytest", RerunRunner.Pytest)]
    [InlineData("poetry run python -m pytest", RerunRunner.Pytest)]
    [InlineData("pipenv run pytest", RerunRunner.Pytest)]
    public void LaunchersAreSeenThrough(string command, RerunRunner runner) =>
        Assert.Equal(runner, PlanOf(command).Runner);

    [Fact]
    public void AKnownRunnerIsNamedWithItsWholeLauncher() =>
        AssertUnavailable(PlanOf("pnpm exec vitest"), RerunRunner.Vitest, RerunUnavailableReason.NotBuilt, "pnpm exec vitest");

    [Fact]
    public void AnEmptyCommandCantReRun() =>
        AssertUnavailable(PlanOf(""), RerunRunner.Unknown, RerunUnavailableReason.EmptyCommand, null);

    [Theory]
    [InlineData("npx")]
    [InlineData("pnpm exec")]
    [InlineData("uv run")]
    public void ALauncherAloneIsAnEmptyCommand(string command) =>
        AssertUnavailable(PlanOf(command), RerunRunner.Unknown, RerunUnavailableReason.EmptyCommand, null);

    [Theory]
    [InlineData("dotnet test")]
    [InlineData("/usr/share/dotnet/DOTNET.exe test")]
    public void DotnetTestIsBuilt(string command) =>
        Assert.Equal(RerunRunner.DotnetTestVSTest, PlanOf(command).Runner);

    [Fact]
    public void ATemplateWinsOverABuiltInRunner()
    {
        RerunPlan plan = Plan(["dotnet", "test"], [Test()], template: "run {fqn}");

        Assert.Equal(RerunRunner.Template, plan.Runner);
        Assert.Equal(["run", Adds], Only(plan).Argv);
    }

    [Fact]
    public void AnInvalidTemplateIsUnavailableNotABuiltInFallback()
    {
        RerunPlan plan = Plan(["dotnet", "test"], [Test()], template: "run {nme}");

        Assert.Equal(RerunRunner.Template, plan.Runner);
        Assert.Empty(plan.Invocations);
        Assert.Equal((RerunUnavailableReason.InvalidTemplate, null), (plan.Unavailable!.Reason, plan.Unavailable.Program));
        Assert.Equal(
            ["unknown placeholder '{nme}'; use name, fqn, class, method, file or results"], plan.Unavailable.TemplateErrors);
    }
}
