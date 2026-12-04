// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Findings;
using Xping.Session.Identity;

namespace Xping.Core.Rules;

/// <summary>
/// The well-formedness checks of a rule's output (Spec 004 §8, Spec 018 §3.5). The engine drops a
/// rule's findings when any fails; the test harness asserts none does. One list for both.
/// </summary>
public static class FindingChecks
{
    /// <summary>
    /// Lists what is wrong with a rule's findings, the first problem first. A null list or element
    /// comes first; then the findings are checked in <see cref="FindingOrder"/>, so the first
    /// problem doesn't depend on the order the rule returned them in.
    /// </summary>
    /// <remarks>
    /// A problem holds the finding ID and a fixed problem name only: never a message, evidence,
    /// subject key or rule ID from the finding, which may carry untrusted text of any length.
    /// </remarks>
    /// <param name="rule">The descriptor of the rule that returned them.</param>
    /// <param name="findings">What it returned; null is a problem.</param>
    /// <returns>The problems; empty when the findings are well formed.</returns>
    public static IReadOnlyList<string> Problems(RuleDescriptor rule, IReadOnlyList<Finding>? findings)
    {
        ArgumentNullException.ThrowIfNull(rule);

        if (findings is null)
            return ["the list is null"];
        if (findings.Any(finding => finding is null))
            return ["the list holds a null finding"];

        List<string> problems = [];
        HashSet<string> reported = new(StringComparer.Ordinal);
        Dictionary<string, int> counts = findings
            .GroupBy(f => f.Id.Value, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        foreach (Finding finding in findings.Order(FindingOrder.Comparer))
        {
            // The ID is safe to quote: FindingIds alone builds one, always xf_ and 16 hex digits.
            string id = finding.Id.Value;
            if (counts[id] > 1 && reported.Add(id))
                problems.Add(string.Create(CultureInfo.InvariantCulture, $"{id} is returned {counts[id]} times"));

            Check(problems, finding, rule);
        }

        return problems;
    }

    private static void Check(List<string> problems, Finding finding, RuleDescriptor rule)
    {
        string id = finding.Id.Value;
        if (!string.Equals(finding.RuleId, rule.Id, StringComparison.Ordinal))
            problems.Add($"{id} has another rule's ID");
        if (!string.Equals(id, FindingIds.Hash(finding.RuleId, finding.Subject.Anchor, finding.Discriminator), StringComparison.Ordinal))
            problems.Add($"{id} is not the hash of its rule ID, anchor and discriminator");

        if (finding.Subject is TestSubject test)
        {
            if (!test.Key.StartsWith(IdentityKeys.FingerprintPrefix, StringComparison.Ordinal)
                && !test.Key.StartsWith(IdentityKeys.FqnPrefix, StringComparison.Ordinal))
            {
                problems.Add($"{id} has a subject key that is neither fp: nor fqn:");
            }

            if (test.Origin == SubjectOrigin.Facts
                && !string.Equals(IdentityKeys.DeclarationKey(test.Key), test.Key, StringComparison.Ordinal))
            {
                problems.Add($"{id} is a facts finding with a subject key that has a class or case part");
            }
        }

        if (!finding.Evidence.Any(e => e.Source is not (EvidenceSource.History or EvidenceSource.Verdict)))
            problems.Add($"{id} has no evidence from the diff or the results");
        if (finding.Evidence.Count(e => e.Source == EvidenceSource.Verdict) > 1)
            problems.Add($"{id} has more than one verdict");

        CheckText(problems, $"{id} message", finding.Message);
        for (int i = 0; i < finding.Evidence.Length; i++)
            CheckText(problems, string.Create(CultureInfo.InvariantCulture, $"{id} evidence {i + 1} text"), finding.Evidence[i].Text);

        if (finding.Ceiling is not null and not (PolicyLevel.Info or PolicyLevel.Warn))
            problems.Add($"{id} has a ceiling other than info or warn");
        if (finding.Ceiling is not null && rule.LevelLocked)
            problems.Add($"{id} has a ceiling on a level-locked rule");
        if (finding.Confidence == DetectionConfidence.Medium && finding.Ceiling != PolicyLevel.Info)
            problems.Add($"{id} is medium confidence without ceiling info");
        if (finding.Confidence == DetectionConfidence.Medium && rule.LevelLocked)
            problems.Add($"{id} is medium confidence on a level-locked rule");
    }

    private static void CheckText(List<string> problems, string what, string text)
    {
        if (string.IsNullOrEmpty(text))
            problems.Add($"{what} is empty");
        else if (text.Length > FindingText.MaxSentenceLength)
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"{what} is {text.Length} code units, over {FindingText.MaxSentenceLength}"));
    }
}
