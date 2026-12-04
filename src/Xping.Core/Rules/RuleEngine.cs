// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Diagnostics;
using Xping.Core.Findings;

namespace Xping.Core.Rules;

/// <summary>
/// Runs the rules of one check (Spec 018 §3): skips the off ones and the ones missing a required
/// input, isolates each rule's failure, and returns every finding in <see cref="FindingOrder"/>.
/// Pure apart from the clock, which only measures.
/// </summary>
public static class RuleEngine
{
    /// <summary>Runs <paramref name="rules"/> sequentially, in list order.</summary>
    /// <param name="rules">The rules; no two with one ID.</param>
    /// <param name="inputs">Everything available in this run.</param>
    /// <param name="offRuleIds">The rules policy turns off everywhere (§3.2); empty for none.</param>
    /// <param name="time">Measures each rule (§3.7); <see cref="TimeProvider.System"/> in production.</param>
    /// <param name="cancellationToken">The run's token. Its cancellation stops the run.</param>
    /// <returns>The findings before policy, XPD029 and XPD030, and one run per rule.</returns>
    /// <exception cref="ArgumentException">Two rules have the same ID.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static RuleEngineResult Run(
        IReadOnlyList<IRule> rules,
        RuleInputs inputs,
        IReadOnlySet<string> offRuleIds,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(offRuleIds);
        ArgumentNullException.ThrowIfNull(time);

        RuleDescriptor[] descriptors = [.. rules.Select(Describe)];
        string? duplicate = descriptors.GroupBy(d => d.Id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1)?.Key;
        if (duplicate is not null)
            throw new ArgumentException($"Two rules have the ID {duplicate}.", nameof(rules));

        List<Finding> findings = [];
        List<Diagnostic> failures = [];
        List<RuleRun> runs = [];
        SortedDictionary<RuleInput, List<string>> skips = [];

        for (int i = 0; i < rules.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IRule rule = rules[i];
            RuleDescriptor descriptor = descriptors[i];

            // §3.2: a level-locked rule (XP005) is never off.
            if (offRuleIds.Contains(descriptor.Id) && !descriptor.LevelLocked)
            {
                runs.Add(new RuleRun(descriptor.Id, RuleRunState.Off, TimeSpan.Zero, 0, null));
                continue;
            }

            long start = time.GetTimestamp();
            RuleInput[] missing =
            [
                .. descriptor.Inputs.Where(r => r.Required && IsMissing(inputs, r.Input)).Select(r => r.Input).Distinct(),
            ];
            if (missing.Length > 0)
            {
                foreach (RuleInput input in missing)
                {
                    if (!skips.TryGetValue(input, out List<string>? skipped))
                        skips[input] = skipped = [];
                    skipped.Add(descriptor.Id);
                }

                runs.Add(new RuleRun(descriptor.Id, RuleRunState.Skipped, time.GetElapsedTime(start), 0, null));
                continue;
            }

            (RuleRun run, IReadOnlyList<Finding> kept, Diagnostic? failure) = Evaluate(rule, descriptor, inputs, time, start, cancellationToken);
            runs.Add(run);
            findings.AddRange(kept);
            if (failure is not null)
                failures.Add(failure);
        }

        List<Diagnostic> diagnostics = [.. skips.Select(pair => Skipped(pair.Key, pair.Value))];
        diagnostics.AddRange(failures);
        return new RuleEngineResult([.. findings.Order(FindingOrder.Comparer)], diagnostics, runs);
    }

    private static RuleDescriptor Describe(IRule rule)
    {
        if (rule is null)
            throw new ArgumentException("The rule list holds a null rule.", nameof(rule));
        return rule.Descriptor ?? throw new ArgumentException("A rule has no descriptor.", nameof(rule));
    }

    private static (RuleRun Run, IReadOnlyList<Finding> Findings, Diagnostic? Failure) Evaluate(
        IRule rule, RuleDescriptor descriptor, RuleInputs inputs, TimeProvider time, long start, CancellationToken cancellationToken)
    {
        Attempt first = Attempt.Of(rule, descriptor, inputs, cancellationToken);
        if (first.Findings is not null)
            return (new RuleRun(descriptor.Id, RuleRunState.Ran, time.GetElapsedTime(start), first.Findings.Count, null), first.Findings, null);

        // §3.4, Q7: history can't make a rule fail its way out of a finding. A rule that requires
        // history is never retried: it would see null, which §3.3 promises it won't.
        bool retry = inputs.Baselines is not null
            && descriptor.Inputs.Any(r => r.Input == RuleInput.Baselines)
            && !descriptor.Inputs.Any(r => r.Input == RuleInput.Baselines && r.Required);
        if (!retry)
        {
            return (
                new RuleRun(descriptor.Id, RuleRunState.Failed, time.GetElapsedTime(start), 0, first.Error),
                [],
                Failed(descriptor.Id, first, withHistory: false));
        }

        Attempt second = Attempt.Of(rule, descriptor, inputs with { Baselines = null }, cancellationToken);
        TimeSpan elapsed = time.GetElapsedTime(start);
        if (second.Findings is not null)
        {
            return (
                new RuleRun(descriptor.Id, RuleRunState.Ran, elapsed, second.Findings.Count, first.Error),
                second.Findings,
                Failed(descriptor.Id, first, withHistory: true));
        }

        return (
            new RuleRun(descriptor.Id, RuleRunState.Failed, elapsed, 0, second.Error ?? first.Error),
            [],
            Failed(descriptor.Id, second, withHistory: false));
    }

    private static bool IsMissing(RuleInputs inputs, RuleInput input) => input switch
    {
        RuleInput.TestChanges => inputs.TestChanges is null,
        RuleInput.ChangedFiles => inputs.ChangedFiles is null,
        RuleInput.Results => inputs.Results is null,
        RuleInput.Baselines => inputs.Baselines is null,
        RuleInput.PullRequestText => inputs.PullRequestText is null,
        RuleInput.FingerprintSearch => inputs.FingerprintSearch is null,
        _ => throw new ArgumentOutOfRangeException(nameof(input), input, "Unknown rule input."),
    };

    private static Diagnostic Skipped(RuleInput input, List<string> ruleIds)
    {
        string what = input switch
        {
            RuleInput.TestChanges => "No test changes",
            RuleInput.ChangedFiles => "No changed files",
            RuleInput.Results => "No test results",
            RuleInput.Baselines => "No history",
            RuleInput.PullRequestText => "No pull request text",
            RuleInput.FingerprintSearch => "No fingerprint search",
            _ => throw new ArgumentOutOfRangeException(nameof(input), input, "Unknown rule input."),
        };
        ruleIds.Sort(StringComparer.Ordinal);
        return DiagnosticCodes.Create(DiagnosticCodes.RuleSkipped, $"{what}: skipped {string.Join(", ", ruleIds)}.");
    }

    // The exception's type, never its message: a message can quote untrusted input of any length or
    // carry a secret, and XPD030 reaches the PR comment (§3.4).
    private static Diagnostic Failed(string ruleId, Attempt attempt, bool withHistory)
    {
        string message = (attempt.Problem, withHistory) switch
        {
            (null, false) => $"{ruleId} failed ({attempt.Error!.GetType().Name}); its findings are left out.",
            (null, true) => $"{ruleId} failed with history ({attempt.Error!.GetType().Name}); its findings are shown without history evidence.",
            (_, false) => $"{ruleId} returned malformed findings: {attempt.Problem}; its findings are left out.",
            (_, true) => $"{ruleId} returned malformed findings with history: {attempt.Problem}; its findings are shown without history evidence.",
        };
        return DiagnosticCodes.Create(DiagnosticCodes.RuleFailed, message);
    }

    /// <summary>One evaluation: the well-formed findings, or the exception or first problem.</summary>
    private sealed record Attempt(IReadOnlyList<Finding>? Findings, Exception? Error, string? Problem)
    {
        public static Attempt Of(IRule rule, RuleDescriptor descriptor, RuleInputs inputs, CancellationToken cancellationToken)
        {
            try
            {
                IReadOnlyList<Finding>? findings = rule.Evaluate(new RuleContext(descriptor, inputs), cancellationToken);
                IReadOnlyList<string> problems = FindingChecks.Problems(descriptor, findings);
                return problems.Count > 0 ? new Attempt(null, null, problems[0]) : new Attempt([.. findings!], null, null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
#pragma warning disable CA1031 // Isolation is the point (§3.4): any rule bug costs that rule's findings, nothing else.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                return new Attempt(null, exception, null);
            }
        }
    }
}

/// <summary>What one engine run gave (Spec 018 §3.1).</summary>
/// <param name="Findings">The findings before policy, in <see cref="FindingOrder"/>.</param>
/// <param name="Diagnostics">Every XPD029 in input order, then each XPD030 in list order.</param>
/// <param name="Runs">One per rule, in list order.</param>
public sealed record RuleEngineResult(
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyList<RuleRun> Runs);

/// <summary>How one rule's run went (Spec 018 §3.1), for the verbose log.</summary>
/// <param name="RuleId">The rule's ID.</param>
/// <param name="State">Whether it ran.</param>
/// <param name="Elapsed">The input check and the rule, retry included; zero when off.</param>
/// <param name="Findings">How many findings it kept.</param>
/// <param name="Error">The exception of a rule that threw, for the verbose log; null otherwise.</param>
public sealed record RuleRun(string RuleId, RuleRunState State, TimeSpan Elapsed, int Findings, Exception? Error);

/// <summary>What happened to one rule in an engine run.</summary>
public enum RuleRunState
{
    /// <summary>It ran and its findings are kept.</summary>
    Ran,

    /// <summary>Policy turns it off everywhere; it didn't run.</summary>
    Off,

    /// <summary>A required input is missing; it didn't run (XPD029).</summary>
    Skipped,

    /// <summary>It threw or returned malformed findings; they are left out (XPD030).</summary>
    Failed,
}
