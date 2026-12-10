// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rerun;

namespace Xping.Core.Tests.Rerun;

/// <summary>Builds requests.</summary>
internal static class Reruns
{
    public const string Adds = "Acme.Shop.Tests.CartTests.AddsItem";

    public static RerunTest Test(
        string fullyQualifiedName = Adds,
        string? caseId = null,
        string? concreteClass = null,
        string? displayName = null,
        string? file = null,
        bool indistinct = false,
        string? key = null) =>
        new(
            key ?? "fqn:" + fullyQualifiedName + (caseId is null ? "" : "#" + caseId),
            fullyQualifiedName,
            concreteClass,
            displayName,
            file,
            indistinct);

    public static RerunPlan Plan(
        string[] command,
        RerunTest[] tests,
        DotnetTestMode mode = DotnetTestMode.VSTest,
        string? template = null,
        string workingDirectory = "") =>
        RerunPlanner.Plan(new RerunRequest(command, tests, "/r", workingDirectory, mode, template));

    public static RerunPlan VSTest(params RerunTest[] tests) => Plan(["dotnet", "test"], tests);

    public static RerunPlan Template(string template, params RerunTest[] tests) =>
        Plan(["npm", "test"], tests, template: template);

    public static RerunInvocation Only(RerunPlan plan) => Assert.Single(plan.Invocations);

    public static string After(RerunInvocation invocation, string option)
    {
        string[] argv = [.. invocation.Argv];
        return argv[Array.IndexOf(argv, option) + 1];
    }
}
