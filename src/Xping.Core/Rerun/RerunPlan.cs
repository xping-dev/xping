// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rerun;

/// <summary>The commands that re-run the selected tests once (Spec 081 §3).</summary>
/// <param name="Runner">The runner the wrapped command starts.</param>
/// <param name="Invocations">
/// The processes to start, in order; empty when <paramref name="Unavailable"/> is set or every test
/// is skipped.
/// </param>
/// <param name="Skipped">The tests that can't be re-run, by key.</param>
/// <param name="Unavailable">Why nothing can be re-run; null when something can.</param>
public sealed record RerunPlan(
    RerunRunner Runner,
    IReadOnlyList<RerunInvocation> Invocations,
    IReadOnlyList<RerunSkip> Skipped,
    RerunUnavailable? Unavailable);

/// <summary>The test runner a command starts.</summary>
public enum RerunRunner
{
    /// <summary>Not one Xping knows.</summary>
    Unknown,

    /// <summary>The team's <c>capture.rerunCommand</c>.</summary>
    Template,

    /// <summary><c>dotnet test</c> with VSTest.</summary>
    DotnetTestVSTest,

    /// <summary><c>dotnet test</c> with Microsoft.Testing.Platform.</summary>
    DotnetTestMtp,

    /// <summary>pytest.</summary>
    Pytest,

    /// <summary>Maven.</summary>
    Maven,

    /// <summary>Gradle.</summary>
    Gradle,

    /// <summary>jest.</summary>
    Jest,

    /// <summary>vitest.</summary>
    Vitest,
}

/// <summary>One process of a re-run attempt.</summary>
/// <param name="Argv">The program and its arguments.</param>
/// <param name="ResultsDirectory">
/// Where the results land; null when the runner writes them where it always does (Spec 081 §7.3).
/// </param>
/// <param name="Scope">What it selects.</param>
/// <param name="Keys">The selected keys it covers, in ordinal order.</param>
/// <param name="CmdSafe">
/// Whether no element of <paramref name="Argv"/> holds a <c>cmd.exe</c> metacharacter (Spec 081 §5.5).
/// </param>
public sealed record RerunInvocation(
    IReadOnlyList<string> Argv,
    string? ResultsDirectory,
    RerunScope Scope,
    IReadOnlyList<string> Keys,
    bool CmdSafe);

/// <summary>What an invocation selects.</summary>
public enum RerunScope
{
    /// <summary>Every case of each method.</summary>
    Method,

    /// <summary>One test.</summary>
    Test,
}

/// <summary>A test that can't be re-run.</summary>
/// <param name="Key">Its key.</param>
/// <param name="Reason">Why.</param>
public sealed record RerunSkip(string Key, RerunSkipReason Reason);

/// <summary>Why a test can't be re-run.</summary>
public enum RerunSkipReason
{
    /// <summary>The key stands for several tests.</summary>
    Indistinct,

    /// <summary>The result carried a custom display name, so the method isn't known.</summary>
    CustomName,

    /// <summary>Its command line would be too long.</summary>
    TooLong,

    /// <summary>The result has no value for a placeholder the template uses.</summary>
    NoValue,
}

/// <summary>Why nothing can be re-run.</summary>
/// <param name="Reason">The reason.</param>
/// <param name="Program">
/// The program the command starts; null for <see cref="RerunUnavailableReason.EmptyCommand"/> and
/// <see cref="RerunUnavailableReason.InvalidTemplate"/>.
/// </param>
/// <param name="TemplateErrors">
/// The template's errors; empty unless <see cref="RerunUnavailableReason.InvalidTemplate"/>.
/// </param>
public sealed record RerunUnavailable(
    RerunUnavailableReason Reason,
    string? Program,
    IReadOnlyList<string> TemplateErrors);

/// <summary>Why nothing can be re-run.</summary>
public enum RerunUnavailableReason
{
    /// <summary>The program isn't a test runner Xping knows.</summary>
    UnknownRunner,

    /// <summary>Xping knows the runner but can't re-run it yet.</summary>
    NotBuilt,

    /// <summary>There is no command.</summary>
    EmptyCommand,

    /// <summary>The team's template has errors.</summary>
    InvalidTemplate,
}
