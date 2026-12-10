// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.ObjectModel;

namespace Xping.Core.Results;

/// <summary>
/// The time <c>check</c> should take (Spec 038 §7, Q24): 30 s in total, and a target per stage.
/// Going over changes only <c>timing</c>: never the verdict, the exit code or a diagnostic.
/// </summary>
public static class CheckBudget
{
    /// <summary>The whole check, process start to the final result: 30 s.</summary>
    public static TimeSpan Total { get; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The target of each stage that has one (Spec 038 §7.1). <c>provider</c> and <c>policy</c> have
    /// none and are absent. The targets sum to 27 s; the 3 s left over is for those two.
    /// </summary>
    public static IReadOnlyDictionary<string, TimeSpan> Targets { get; } = new ReadOnlyDictionary<string, TimeSpan>(
        new Dictionary<string, TimeSpan>(StringComparer.Ordinal)
        {
            [CheckStages.Startup] = TimeSpan.FromSeconds(1),
            [CheckStages.Git] = TimeSpan.FromSeconds(3),
            [CheckStages.Analysis] = TimeSpan.FromSeconds(10),
            [CheckStages.Import] = TimeSpan.FromSeconds(3),
            [CheckStages.History] = TimeSpan.FromSeconds(5),
            [CheckStages.Rules] = TimeSpan.FromSeconds(2),
            [CheckStages.Posting] = TimeSpan.FromSeconds(3),
        });
}

/// <summary>The stage names of <c>timing.stages[]</c> (Spec 007 §3.4, Spec 038 §7.1).</summary>
public static class CheckStages
{
    /// <summary>Process start to the command action.</summary>
    public const string Startup = "startup";

    /// <summary>Provider detection, env reads, API lookups.</summary>
    public const string Provider = "provider";

    /// <summary>Range, deepening, config sides, change set.</summary>
    public const string Git = "git";

    /// <summary>Analyzers, matcher, declared types, fingerprint prefetch, identity scan.</summary>
    public const string Analysis = "analysis";

    /// <summary>Result listing, import, assembly.</summary>
    public const string Import = "import";

    /// <summary>The history read.</summary>
    public const string History = "history";

    /// <summary><c>record</c> only: the change stage, with its diff, rules and policy (Spec 083 §5.2).</summary>
    public const string Change = "change";

    /// <summary>The rule engine.</summary>
    public const string Rules = "rules";

    /// <summary>Policy resolution.</summary>
    public const string Policy = "policy";

    /// <summary>The PR comment and the CI summary.</summary>
    public const string Posting = "posting";

    /// <summary>Every stage, in the order <c>timing.stages[]</c> lists them.</summary>
    public static IReadOnlyList<string> Order { get; } = [Startup, Provider, Git, Analysis, Import, History, Change, Rules, Policy, Posting];
}
