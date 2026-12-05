// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Cli.Fingerprints;

/// <summary>A test <c>--check</c> lists as without a fingerprint (Spec 042 §8.1).</summary>
/// <param name="Path">Repo-relative, <c>/</c>.</param>
/// <param name="Line">Its span's start line.</param>
/// <param name="Name">Its declaring name.</param>
/// <param name="Reason">Its marker problem (§5.3); null when <c>add</c> would mark it.</param>
internal sealed record MissingTest(string Path, int Line, string Name, NotAddedReason? Reason);

/// <summary>One use of a fingerprint value (Spec 042 §8.2): one path and declaring name.</summary>
/// <param name="Path">Repo-relative, <c>/</c>.</param>
/// <param name="Line">The first line among that name's declarations that hold the value.</param>
/// <param name="Name">The declaring name.</param>
internal sealed record FingerprintUse(string Path, int Line, string Name);

/// <summary>A value with two or more uses (Spec 042 §8.2).</summary>
/// <param name="Value">The value.</param>
/// <param name="Uses">Every use, by path, then line.</param>
internal sealed record DuplicateFingerprint(string Value, IReadOnlyList<FingerprintUse> Uses);

/// <summary>What <c>--check</c> found, for the report (Spec 042 §9.2).</summary>
/// <param name="Tests">The tests in scope.</param>
/// <param name="Missing">The tests without a fingerprint, by path, then line.</param>
/// <param name="Duplicates">The values on more than one test, by their first use.</param>
/// <param name="Generated">The generated files in scope left alone.</param>
/// <param name="NotTestFiles">The given files that aren't test files.</param>
/// <param name="EmptyDirectories">The given directories with no test file.</param>
internal sealed record FingerprintCheckOutcome(
    int Tests,
    IReadOnlyList<MissingTest> Missing,
    IReadOnlyList<DuplicateFingerprint> Duplicates,
    int Generated,
    IReadOnlyList<string> NotTestFiles,
    IReadOnlyList<string> EmptyDirectories)
{
    /// <summary>Gets a value indicating whether anything was found (exit 3).</summary>
    public bool Failed => Missing.Count > 0 || Duplicates.Count > 0;
}

/// <summary><c>fingerprint add --check</c>'s findings from the plans (Spec 042 §8).</summary>
internal static class FingerprintCheck
{
    /// <summary>The tests in scope without a fingerprint (§8.1): those the plan would mark, and those with a marker problem.</summary>
    /// <param name="plans">The plans of the files in scope.</param>
    /// <returns>By path, then line, then name.</returns>
    public static IReadOnlyList<MissingTest> Missing(IEnumerable<FingerprintPlan> plans)
    {
        ArgumentNullException.ThrowIfNull(plans);
        List<MissingTest> missing = [];
        foreach (FingerprintPlan plan in plans)
        {
            foreach (PlannedTest test in plan.Tests)
            {
                if (test.Action == TestAction.HasFingerprint)
                    continue;
                NotAddedReason? reason = test.Action switch
                {
                    TestAction.NotLiteral => NotAddedReason.NotLiteral,
                    TestAction.Conflict => NotAddedReason.Conflict,
                    TestAction.NoPlace => NotAddedReason.NoPlace,
                    TestAction.TwinsDisagree => NotAddedReason.TwinsDisagree,
                    _ => null,
                };
                missing.Add(new MissingTest(plan.Path, test.Span.Line, test.Name, reason));
            }
        }

        return [.. missing
            .OrderBy(t => t.Path, StringComparer.Ordinal)
            .ThenBy(t => t.Line)
            .ThenBy(t => t.Name, StringComparer.Ordinal)];
    }

    /// <summary>
    /// The values with two or more uses (§8.2). A use is one path and declaring name, so twins and
    /// overloads are one use.
    /// </summary>
    /// <param name="plans">The plans of every test file read: the whole repository.</param>
    /// <param name="inScope">Whether a path is in scope; a duplicate is listed when one of its uses is.</param>
    /// <returns>By first use (path, then line), then value; each one's uses by path, then line, then name.</returns>
    public static IReadOnlyList<DuplicateFingerprint> Duplicates(IEnumerable<FingerprintPlan> plans, Func<string, bool> inScope)
    {
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(inScope);

        Dictionary<string, Dictionary<(string Path, string Name), int>> uses = new(StringComparer.Ordinal);
        foreach (FingerprintPlan plan in plans)
        {
            foreach (PlannedTest test in plan.Tests)
            {
                foreach (string value in test.Values)
                {
                    if (!uses.TryGetValue(value, out Dictionary<(string, string), int>? byTest))
                        uses[value] = byTest = [];
                    (string, string) key = (plan.Path, test.Name);
                    byTest[key] = byTest.TryGetValue(key, out int line) ? Math.Min(line, test.Span.Line) : test.Span.Line;
                }
            }
        }

        List<DuplicateFingerprint> duplicates = [];
        foreach ((string value, Dictionary<(string Path, string Name), int> byTest) in uses)
        {
            if (byTest.Count < 2 || !byTest.Keys.Any(k => inScope(k.Path)))
                continue;

            duplicates.Add(new DuplicateFingerprint(value, [.. byTest
                .Select(u => new FingerprintUse(u.Key.Path, u.Value, u.Key.Name))
                .OrderBy(u => u.Path, StringComparer.Ordinal)
                .ThenBy(u => u.Line)
                .ThenBy(u => u.Name, StringComparer.Ordinal)]));
        }

        return [.. duplicates
            .OrderBy(d => d.Uses[0].Path, StringComparer.Ordinal)
            .ThenBy(d => d.Uses[0].Line)
            .ThenBy(d => d.Value, StringComparer.Ordinal)];
    }
}
