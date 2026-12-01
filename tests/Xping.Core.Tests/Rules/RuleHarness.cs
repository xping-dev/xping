// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Session.Identity;

namespace Xping.Core.Tests.Rules;

/// <summary>
/// The three checks every rule spec runs over its fixtures (Spec 004 §8). Each builds its
/// <see cref="RuleContext"/> from the rule's own descriptor, so reading an undeclared input throws
/// <see cref="UndeclaredRuleInputException"/> out of the check.
/// </summary>
internal static class RuleHarness
{
    private static readonly ulong[] ShuffleSeeds = [1, 2, 3];

    /// <summary>
    /// History never lowers a finding: with any baselines, the sorted findings keep their IDs, order,
    /// subject, discriminator, locations, confidence, ceiling and non-history evidence.
    /// </summary>
    public static void AssertHistoryInvariant(IRule rule, RuleInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(inputs);

        IReadOnlyList<Finding> without = Evaluate(rule, inputs with { Baselines = null });
        foreach (IBaselineSource source in AdversarialBaselines.All(inputs))
        {
            IReadOnlyList<Finding> with = Evaluate(rule, inputs with { Baselines = source });
            string? difference = HistoryDifference(without, with);
            if (difference is not null)
                Assert.Fail($"{rule.Descriptor.Id} with {source} baselines: {difference}");
        }
    }

    /// <summary>
    /// The findings don't depend on the order of the input lists: three shuffles of
    /// <c>TestChanges</c>, <c>ChangedFiles</c> and <c>Results.Sessions</c> give equal sorted findings.
    /// </summary>
    public static void AssertDeterministic(IRule rule, RuleInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(inputs);

        IReadOnlyList<Finding> expected = Evaluate(rule, inputs);
        foreach (ulong seed in ShuffleSeeds)
        {
            SplitMix64 random = new(seed);
            RuleInputs shuffled = inputs with
            {
                TestChanges = inputs.TestChanges is null ? null : random.Shuffle(inputs.TestChanges),
                ChangedFiles = inputs.ChangedFiles is null ? null : random.Shuffle(inputs.ChangedFiles),
                Results = inputs.Results is null ? null : inputs.Results with { Sessions = random.Shuffle(inputs.Results.Sessions) },
            };

            IReadOnlyList<Finding> actual = Evaluate(rule, shuffled);
            if (!expected.SequenceEqual(actual))
                Assert.Fail($"{rule.Descriptor.Id} with inputs shuffled (seed {seed}): {ListDifference(expected, actual)}");
        }
    }

    /// <summary>Every finding is well formed (§8): IDs, subjects, evidence, text, ceiling, confidence.</summary>
    public static void AssertWellFormed(IRule rule, RuleInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(inputs);

        RuleDescriptor descriptor = rule.Descriptor;
        IReadOnlyList<Finding> findings = Evaluate(rule, inputs);
        List<string> problems = [];

        foreach (IGrouping<string, Finding> duplicate in findings.GroupBy(f => f.Id.Value, StringComparer.Ordinal).Where(g => g.Count() > 1))
            problems.Add($"{duplicate.Key} is returned {duplicate.Count()} times");

        foreach (Finding finding in findings)
        {
            string id = finding.Id.Value;
            if (!string.Equals(finding.RuleId, descriptor.Id, StringComparison.Ordinal))
                problems.Add($"{id} has rule ID {finding.RuleId}, not {descriptor.Id}");
            if (!string.Equals(id, FindingIds.Hash(finding.RuleId, finding.Subject.Anchor, finding.Discriminator), StringComparison.Ordinal))
                problems.Add($"{id} is not the hash of its rule ID, anchor and discriminator");

            if (finding.Subject is TestSubject test)
            {
                if (!test.Key.StartsWith(IdentityKeys.FingerprintPrefix, StringComparison.Ordinal)
                    && !test.Key.StartsWith(IdentityKeys.FqnPrefix, StringComparison.Ordinal))
                {
                    problems.Add($"{id} has subject key '{test.Key}', which is neither fp: nor fqn:");
                }

                if (test.Origin == SubjectOrigin.Facts
                    && !string.Equals(IdentityKeys.DeclarationKey(test.Key), test.Key, StringComparison.Ordinal))
                {
                    problems.Add($"{id} is a facts finding with subject key '{test.Key}', which has a class or case part");
                }
            }

            if (!finding.Evidence.Any(e => e.Source is not (EvidenceSource.History or EvidenceSource.Verdict)))
                problems.Add($"{id} has no evidence from the diff or the results");
            if (finding.Evidence.Count(e => e.Source == EvidenceSource.Verdict) > 1)
                problems.Add($"{id} has more than one verdict");

            CheckText(problems, $"{id} message", finding.Message);
            foreach (Evidence item in finding.Evidence)
                CheckText(problems, $"{id} evidence '{item.Kind}' text", item.Text);

            if (finding.Ceiling is { } ceiling and not (PolicyLevel.Info or PolicyLevel.Warn))
                problems.Add($"{id} has ceiling {ceiling}, not info or warn");
            if (finding.Ceiling is not null && descriptor.LevelLocked)
                problems.Add($"{id} has a ceiling on a level-locked rule");
            if (finding.Confidence == DetectionConfidence.Medium && finding.Ceiling != PolicyLevel.Info)
                problems.Add($"{id} is medium confidence without ceiling info");
            if (finding.Confidence == DetectionConfidence.Medium && descriptor.LevelLocked)
                problems.Add($"{id} is medium confidence on a level-locked rule");
        }

        if (problems.Count > 0)
            Assert.Fail($"{descriptor.Id} returned malformed findings: {string.Join("; ", problems)}.");
    }

    /// <summary>Evaluates the rule with its own context and sorts the findings with <see cref="FindingOrder"/>.</summary>
    public static IReadOnlyList<Finding> Evaluate(IRule rule, RuleInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(rule);
        IReadOnlyList<Finding> findings = rule.Evaluate(new RuleContext(rule.Descriptor, inputs), CancellationToken.None);
        return [.. findings.Order(FindingOrder.Comparer)];
    }

    private static void CheckText(List<string> problems, string what, string text)
    {
        if (string.IsNullOrEmpty(text))
            problems.Add($"{what} is empty");
        else if (text.Length > FindingText.MaxSentenceLength)
            problems.Add($"{what} is {text.Length} code units, over {FindingText.MaxSentenceLength}");
    }

    private static string? HistoryDifference(IReadOnlyList<Finding> without, IReadOnlyList<Finding> with)
    {
        string[] withoutIds = [.. without.Select(f => f.Id.Value)];
        string[] withIds = [.. with.Select(f => f.Id.Value)];
        if (!withoutIds.SequenceEqual(withIds, StringComparer.Ordinal))
        {
            StringBuilder message = new("history changed the findings.");
            foreach (Finding removed in without.Where(f => !withIds.Contains(f.Id.Value, StringComparer.Ordinal)))
                message.Append(" Removed ").Append(Describe(removed)).Append('.');
            foreach (Finding added in with.Where(f => !withoutIds.Contains(f.Id.Value, StringComparer.Ordinal)))
                message.Append(" Added ").Append(Describe(added)).Append('.');
            if (withoutIds.Order(StringComparer.Ordinal).SequenceEqual(withIds.Order(StringComparer.Ordinal), StringComparer.Ordinal))
                message.Append(" Same IDs, other order.");
            return message.ToString();
        }

        for (int i = 0; i < without.Count; i++)
        {
            Finding a = without[i];
            Finding b = with[i];
            string? field =
                a.Subject != b.Subject ? "subject"
                : !string.Equals(a.Discriminator, b.Discriminator, StringComparison.Ordinal) ? "discriminator"
                : !a.Locations.SequenceEqual(b.Locations) ? "locations"
                : a.Confidence != b.Confidence ? "confidence"
                : a.Ceiling != b.Ceiling ? "ceiling"
                : !NonHistoryEvidence(a).SequenceEqual(NonHistoryEvidence(b)) ? "evidence other than history and verdict"
                : null;
            if (field is not null)
                return $"history changed the {field} of {Describe(a)}.";
        }

        return null;
    }

    private static IEnumerable<Evidence> NonHistoryEvidence(Finding finding) =>
        finding.Evidence.Where(e => e.Source is not (EvidenceSource.History or EvidenceSource.Verdict));

    private static string ListDifference(IReadOnlyList<Finding> expected, IReadOnlyList<Finding> actual)
    {
        if (expected.Count != actual.Count)
            return $"{expected.Count} findings became {actual.Count}: [{string.Join(", ", expected.Select(Describe))}] vs [{string.Join(", ", actual.Select(Describe))}]";

        int index = Enumerable.Range(0, expected.Count).First(i => !expected[i].Equals(actual[i]));
        return $"finding {index + 1} was {Describe(expected[index])}, became {Describe(actual[index])}";
    }

    private static string Describe(Finding finding) =>
        $"{finding.Id.Value} ({finding.RuleId} on {finding.Subject.Anchor})";
}
