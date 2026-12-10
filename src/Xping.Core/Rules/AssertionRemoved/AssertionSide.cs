// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.AssertionRemoved;

/// <summary>
/// The assertions and helper calls of one side of a group (Spec 028 §5): its versions' assertions
/// in group order, a check repeated across the side's tests counted once.
/// </summary>
internal sealed class AssertionSide
{
    private AssertionSide(
        IReadOnlyList<AssertionFact> assertions,
        IReadOnlyList<TestVersion> owners,
        IReadOnlyDictionary<string, int> helperCounts)
    {
        Assertions = assertions;
        Owners = owners;
        HelperCounts = helperCounts;
    }

    /// <summary>The assertions, in group order.</summary>
    public IReadOnlyList<AssertionFact> Assertions { get; }

    /// <summary>The version each assertion of <see cref="Assertions"/> is in, index for index.</summary>
    public IReadOnlyList<TestVersion> Owners { get; }

    /// <summary>Per helper name, its highest call count in any one test of the side.</summary>
    public IReadOnlyDictionary<string, int> HelperCounts { get; }

    /// <summary>The number of live assertions: the count §6 compares.</summary>
    public int LiveCount => Assertions.Count(AssertionPairs.IsLive);

    /// <summary>The number of swallowed assertions.</summary>
    public int SwallowedCount => Assertions.Count(AssertionPairs.IsSwallowed);

    /// <summary>The number of trivial assertions that aren't swallowed.</summary>
    public int TrivialCount => Assertions.Count(a => !AssertionPairs.IsSwallowed(a) && a.Level == AssertionLevel.Trivial);

    /// <summary>Builds a side from its versions, in group order.</summary>
    /// <param name="versions">The side's versions.</param>
    /// <returns>The side.</returns>
    public static AssertionSide Of(IReadOnlyList<TestVersion> versions)
    {
        List<AssertionFact> assertions = [];
        List<TestVersion> owners = [];
        Dictionary<string, int> helpers = new(StringComparer.Ordinal);

        // A merge usually keeps one of two equal checks and a split repeats one in each piece:
        // neither changes what is checked, so a key counts as often as in the test that has it most.
        Dictionary<string, int> seen = new(StringComparer.Ordinal);
        foreach (TestVersion version in versions)
        {
            Dictionary<string, int> here = new(StringComparer.Ordinal);
            foreach (AssertionFact assertion in version.Test.Assertions)
            {
                if (AssertionPairs.IsLive(assertion))
                {
                    string key = Key(assertion);
                    int count = here[key] = here.GetValueOrDefault(key) + 1;
                    if (count <= seen.GetValueOrDefault(key))
                        continue;
                }

                assertions.Add(assertion);
                owners.Add(version);
            }

            foreach ((string key, int count) in here)
                seen[key] = Math.Max(count, seen.GetValueOrDefault(key));

            foreach (IGrouping<string, HelperCall> calls in version.Test.HelperCalls.GroupBy(c => c.Name, StringComparer.Ordinal))
                helpers[calls.Key] = Math.Max(calls.Count(), helpers.GetValueOrDefault(calls.Key));
        }

        return new AssertionSide(assertions, owners, helpers);
    }

    // Matcher, root, aspect, expected value and parameters: what makes two checks the same check.
    private static string Key(AssertionFact assertion)
    {
        StringBuilder key = new();
        Append(key, assertion.Matcher);
        Append(key, assertion.Subject?.Root);
        Append(key, assertion.Subject is null ? null : AssertionPairs.AspectOf(assertion).ToString());
        Append(key, assertion.Expected?.Fingerprint);
        Append(key, assertion.Expected?.Resolved);
        foreach (NumericParameter parameter in assertion.Parameters.OrderBy(p => p.Role).ThenBy(p => p.Value))
            Append(key, string.Create(CultureInfo.InvariantCulture, $"{parameter.Role}={parameter.Value:R}"));
        return key.ToString();
    }

    // Length-prefixed, so no value can forge a separator; null and empty differ.
    private static void Append(StringBuilder key, string? part)
    {
        if (part is null)
        {
            key.Append("-;");
            return;
        }

        key.Append(part.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(part).Append(';');
    }
}
