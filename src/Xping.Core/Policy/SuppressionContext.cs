// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Policy;

/// <summary>
/// One <see cref="PolicyEngine.Resolve"/> call's suppressions (Spec 019 §6): finds the first that
/// matches a finding and reports the inline comments it had to ignore (XPD032).
/// </summary>
internal sealed class SuppressionContext
{
    private static readonly Comparer<Span> SpanOrder = Comparer<Span>.Create(Span.Compare);

    private readonly IReadOnlyList<AppliedSuppression> config;
    private readonly bool hasDiffBase;

    // The Old of every change whose New is the key (§6.4), every head version in the change set as a
    // key. A finding reaches its version through TestSubject.Version (§6.1), never by key or name.
    private readonly Dictionary<TestVersion, List<TestVersion>> basesOf = [];

    internal SuppressionContext(IReadOnlyList<AppliedSuppression> config, bool hasDiffBase, IReadOnlyList<TestChange> testChanges)
    {
        this.config = config;
        this.hasDiffBase = hasDiffBase;
        foreach (TestChange change in testChanges)
        {
            if (change?.New is not { } version)
                continue;
            if (!basesOf.TryGetValue(version, out List<TestVersion>? bases))
                basesOf[version] = bases = [];
            if (change.Old is { } old && !bases.Contains(old))
                bases.Add(old);
        }
    }

    /// <summary>The first suppression that matches: inline in span order, then config in head's order (§6).</summary>
    internal ReportedSuppression? Find(Finding finding, RuleDescriptor rule) =>
        Inline(finding, rule) ?? Config(finding);

    // §6.1: only a head subject version's comments, with a reason, naming the rule.
    private ReportedSuppression? Inline(Finding finding, RuleDescriptor rule)
    {
        if (!rule.InlineSuppressible
            || finding.Subject is not TestSubject { Version: { Side: LocationSide.Head } version })
        {
            return null;
        }

        foreach (SuppressionFact comment in version.Test.Suppressions.OrderBy(c => c.Span, SpanOrder))
        {
            string reason = SuppressionReasons.Clean(comment.Reason);
            if (reason.Length == 0 || !comment.Rules.Contains(rule.Id, StringComparer.Ordinal))
                continue;
            bool? added = hasDiffBase ? !AllBasesHave(version, rule.Id) : null;
            return new ReportedSuppression(
                SuppressionSource.Inline,
                [.. comment.Rules.Where(id => RuleCatalog.Find(id) is not null).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
                reason,
                version.Path,
                comment.Span.Line,
                AddedInChange: added);
        }

        return null;
    }

    // §6.4: not new only when every paired base version has a reasoned comment naming the rule; an
    // added test has none.
    private bool AllBasesHave(TestVersion version, string ruleId) =>
        basesOf.TryGetValue(version, out List<TestVersion>? bases)
        && bases.Count > 0
        && bases.All(old => old.Test.Suppressions.Any(comment =>
            comment.Rules.Contains(ruleId, StringComparer.Ordinal)
            && SuppressionReasons.Clean(comment.Reason).Length > 0));

    // §6.2: head's order; a suppression new in head never reaches a deleted test.
    private ReportedSuppression? Config(Finding finding)
    {
        foreach (AppliedSuppression applied in config)
        {
            if (!applied.InBase && finding.Subject is TestSubject { OnHead: false })
                continue;
            Suppression suppression = applied.Suppression;
            if (!suppression.Matches(finding))
                continue;

            // Spec 005 §8 refuses a config reason empty after cleaning; one built in code isn't applied either.
            string reason = SuppressionReasons.Clean(suppression.Reason);
            if (reason.Length == 0)
                continue;
            return new ReportedSuppression(
                SuppressionSource.Config,
                [.. suppression.Rules.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
                reason,
                ConfigLocation.FileName,
                suppression.Line,
                Test: (suppression.Target as TestTarget)?.Value,
                Path: (suppression.Target as PathTarget)?.Pattern.Pattern,
                AddedInChange: hasDiffBase ? !applied.InBase : null);
        }

        return null;
    }

    /// <summary>
    /// XPD032 for each inline comment on a head version that is new in the change or names the rule
    /// of a finding on that version that resolved above <c>off</c> (§6.5). One per comment, by path
    /// and span, in path then span order.
    /// </summary>
    internal IReadOnlyList<Diagnostic> Ignored(IReadOnlyList<ResolvedFinding> resolved)
    {
        // The rules with a finding above off on each version: a comment naming one of them mattered.
        var ruled = new Dictionary<TestVersion, HashSet<string>>();
        foreach (ResolvedFinding item in resolved)
        {
            if (item.Finding.Subject is TestSubject { Version: { } version })
            {
                if (!ruled.TryGetValue(version, out HashSet<string>? ids))
                    ruled[version] = ids = new HashSet<string>(StringComparer.Ordinal);
                ids.Add(item.Finding.RuleId);
            }
        }

        var seen = new HashSet<(string Path, Span Span)>();
        var found = new List<(string Path, Span Span, string Message)>();
        foreach (TestVersion version in basesOf.Keys)
        {
            foreach (SuppressionFact comment in version.Test.Suppressions)
            {
                if (!seen.Add((version.Path, comment.Span)))
                    continue;
                bool mattered = ruled.TryGetValue(version, out HashSet<string>? ids) && comment.Rules.Any(ids.Contains);
                if (!mattered && !IsNew(version, comment))
                    continue;
                if (Problem(comment) is { } message)
                    found.Add((version.Path, comment.Span, message));
            }
        }

        return
        [
            .. found
                .OrderBy(f => f.Path, StringComparer.Ordinal)
                .ThenBy(f => f.Span, SpanOrder)
                .Select(f => DiagnosticCodes.Create(
                    DiagnosticCodes.InlineSuppressionIgnored, f.Message, f.Path, f.Span.Line, f.Span.Column)),
        ];
    }

    // §6.5: new unless a paired base version has a comment naming the same rule IDs, as a set; the
    // reason doesn't count, as for Spec 005 §6.2's key.
    private bool IsNew(TestVersion version, SuppressionFact comment)
    {
        var rules = new HashSet<string>(comment.Rules, StringComparer.Ordinal);
        return !basesOf[version].Any(old => old.Test.Suppressions.Any(c => rules.SetEquals(c.Rules)));
    }

    // §6.5: the first problem, in the table's order.
    private static string? Problem(SuppressionFact comment)
    {
        if (SuppressionReasons.Clean(comment.Reason).Length == 0)
            return "`xping:ignore` has no reason, so it suppresses nothing; add one after ':'";

        // TODO(spec): Spec 075 §10.2 ignores an unknown ID in the paid range XP500–XP999 without XPD032.
        if (comment.Rules.FirstOrDefault(id => RuleCatalog.Find(id) is null) is { } unknown)
            return $"`xping:ignore` names {unknown}, which this Xping doesn't know; that ID is ignored";

        if (comment.Rules.Select(RuleCatalog.Find).FirstOrDefault(rule => rule is { InlineSuppressible: false }) is { } unreachable)
        {
            string key = unreachable.SuggestedSuppressionKey == SuppressionTargetKind.Path ? "path" : "test";
            return $"`xping:ignore` can't suppress {unreachable.Id}: its findings aren't tied to a test's source; "
                + $"add a `{key}` entry to `.xping.yml`";
        }

        return null;
    }
}
