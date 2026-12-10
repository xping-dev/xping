// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Executions;

namespace Xping.Core.Rerun;

/// <summary>What to re-run, and how the first run was started (Spec 081 §3).</summary>
/// <param name="Command">The wrapped command's argv.</param>
/// <param name="Tests">The tests to re-run, in any order.</param>
/// <param name="ResultsDirectory">This attempt's results directory. Only joined with <c>/&lt;n&gt;</c>.</param>
/// <param name="WorkingDirectory">
/// The directory the command runs in, repo-relative with <c>/</c> (empty at the root).
/// </param>
/// <param name="DotnetMode">How <c>dotnet test</c> runs tests here; ignored for other commands.</param>
/// <param name="Template">The team's <c>capture.rerunCommand</c>; null when not set.</param>
public sealed record RerunRequest(
    IReadOnlyList<string> Command,
    IReadOnlyList<RerunTest> Tests,
    string ResultsDirectory,
    string WorkingDirectory,
    DotnetTestMode DotnetMode,
    string? Template);

/// <summary>One test to re-run.</summary>
/// <param name="Key">The identity key.</param>
/// <param name="FullyQualifiedName">The fully qualified name.</param>
/// <param name="ConcreteClass">The class the test ran on, when it isn't the declaring one.</param>
/// <param name="DisplayName">The name the runner printed.</param>
/// <param name="SourceFile">The declaring file, repo-relative with <c>/</c>.</param>
/// <param name="Indistinct">Whether the key stands for several tests.</param>
public sealed record RerunTest(
    string Key,
    string FullyQualifiedName,
    string? ConcreteClass,
    string? DisplayName,
    string? SourceFile,
    bool Indistinct)
{
    /// <summary>The test an execution ran.</summary>
    /// <param name="execution">The execution.</param>
    /// <returns>The test.</returns>
    public static RerunTest From(TestExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);

        TestIdentity identity = execution.Identity;
        return new RerunTest(
            identity.Key,
            identity.FullyQualifiedName,
            identity.ConcreteClass,
            identity.DisplayName,
            identity.Source?.File,
            identity.Indistinct == true);
    }
}
